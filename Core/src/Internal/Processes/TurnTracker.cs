namespace Markwardt.LiveAi;

/// <summary>
/// Follows one piece of work of a tool after another: how far it is, whether it takes input or an interrupt, which input the tool has recorded, and whether the process can be used for the next one. Every question and the change that follows from it are one step, so that input and interrupts can come from any thread while the work ends.
/// </summary>
internal interface ITurnTracker
{
    /// <summary>
    /// Gets how far the work is.
    /// </summary>
    TurnState State { get; }

    /// <summary>
    /// Gets a value indicating whether the process can take more work, which it cannot after work that was left before the tool had ended it.
    /// </summary>
    bool IsReusable { get; }

    /// <summary>
    /// Gets the added input that the tool has neither refused nor recorded, oldest first.
    /// </summary>
    IReadOnlyList<TurnInput> Waiting { get; }

    /// <summary>
    /// Gets a value indicating whether the tool has named the prompt and not recorded it yet.
    /// </summary>
    bool IsPromptUnread { get; }

    /// <summary>
    /// Begins work of which nothing was sent yet, and forgets the one before. <see cref="End" /> has to follow.
    /// </summary>
    void Begin();

    /// <summary>
    /// Notes that the work is about to be sent.
    /// </summary>
    /// <param name="id">The identifier the library reports the prompt by, or <see langword="null" /> when no report is wanted.</param>
    /// <param name="takesInput">Whether input can be added to the work.</param>
    void Send(string? id = null, bool takesInput = true);

    /// <summary>
    /// Notes that the tool has taken the work.
    /// </summary>
    /// <param name="name">What the tool calls the prompt when it records it, or <see langword="null" /> when that is not known.</param>
    /// <returns>Whether an interrupt was asked for meanwhile, which is to be passed on now.</returns>
    bool Start(string? name = null);

    /// <summary>
    /// Asks for an interrupt, after which the work takes no more input.
    /// </summary>
    /// <returns>What is to be done.</returns>
    TurnInterrupt Interrupt();

    /// <summary>
    /// Adds input to the work, before it is sent to the tool. While the work itself is being sent this waits until the tool has taken it, so that the input cannot overtake the prompt.
    /// </summary>
    /// <param name="id">The identifier the library reports the input by, or <see langword="null" /> when no report is wanted.</param>
    /// <param name="name">What the tool calls the input when it records it, when that is known already.</param>
    /// <param name="work">The identifier of the prompt whose work the input is meant for, or <see langword="null" /> for whatever runs.</param>
    /// <param name="isDiscardable">Whether work does not go on for the input (<see cref="PromptInput.IsDiscardable" />).</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The input, or <see langword="null" /> when that work takes none or is over.</returns>
    Task<TurnInput?> Add(string? id, string? name = null, string? work = null, bool isDiscardable = false, CancellationToken cancellation = default);

    /// <summary>
    /// Notes that the tool has accepted input.
    /// </summary>
    /// <param name="input">The input.</param>
    /// <param name="name">What the tool calls the input when it records it, or <see langword="null" /> to keep what <see cref="Add" /> was given.</param>
    void Accept(TurnInput input, string? name = null);

    /// <summary>
    /// Forgets input that the tool refused, or that is not waited for any longer.
    /// </summary>
    /// <param name="input">The input.</param>
    void Drop(TurnInput input);

    /// <summary>
    /// Notes that the tool has recorded the prompt or added input.
    /// </summary>
    /// <param name="name">What the tool calls it, or <see langword="null" /> for the oldest that is not recorded.</param>
    /// <returns>The identifier to report, or <see langword="null" /> when there is none.</returns>
    string? Record(string? name);

    /// <summary>
    /// Takes no more input, and waits until the tool has answered what was added.
    /// </summary>
    /// <returns>The identifiers of the input the tool recorded before it had accepted it, which are still to be reported and are forgotten here, and what the tool calls the input it holds without having recorded it, which goes on waiting.</returns>
    Task<(IReadOnlyList<string> Recorded, IReadOnlyList<string> Held)> Settle();

    /// <summary>
    /// Notes that the tool has ended the work.
    /// </summary>
    /// <param name="awaitsInput">Whether the work goes on for added input that is not recorded, as the tool works on that next.</param>
    /// <param name="alsoInterrupted">Whether that holds for interrupted work too, which it does not when the input was taken back with the interrupt.</param>
    /// <returns>Whether the work is over.</returns>
    bool Complete(bool awaitsInput = false, bool alsoInterrupted = true);

    /// <summary>
    /// Ends the work whatever happened. Work that was not completed leaves the process unusable, as the tool may still be busy with it.
    /// </summary>
    void End();
}

/// <inheritdoc />
internal sealed class TurnTracker : ITurnTracker
{
    private readonly object gate = new();

    private readonly List<TurnInput> added = [];

    // What was recorded before the tool's answer told whose name it is.
    private readonly HashSet<string> early = [];

    private TaskCompletionSource sending = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private TurnState state;

    private bool takesInput;

    private bool interruptWhenSent;

    private bool isAbandoned;

    private string? promptId;

    private string? promptName;

    private bool isPromptRead;

    /// <inheritdoc />
    public TurnState State
    {
        get
        {
            lock (gate)
            {
                return state;
            }
        }
    }

    /// <inheritdoc />
    public bool IsReusable
    {
        get
        {
            lock (gate)
            {
                return !isAbandoned;
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<TurnInput> Waiting
    {
        get
        {
            lock (gate)
            {
                return [.. added];
            }
        }
    }

    /// <inheritdoc />
    public bool IsPromptUnread
    {
        get
        {
            lock (gate)
            {
                return promptName is not null && !isPromptRead;
            }
        }
    }

    /// <inheritdoc />
    public void Begin()
    {
        lock (gate)
        {
            Forget();
            state = TurnState.Idle;
            (promptId, promptName, isPromptRead) = (null, null, false);
        }
    }

    /// <inheritdoc />
    public void Send(string? id = null, bool takesInput = true)
    {
        lock (gate)
        {
            state = TurnState.Sending;
            sending = new(TaskCreationOptions.RunContinuationsAsynchronously);
            interruptWhenSent = false;
            promptId = id;
            this.takesInput = takesInput;
        }
    }

    /// <inheritdoc />
    public bool Start(string? name = null)
    {
        lock (gate)
        {
            if (state != TurnState.Sending)
            {
                return false;
            }

            promptName = name;
            state = interruptWhenSent ? TurnState.Interrupted : TurnState.Running;
            sending.TrySetResult();
            return interruptWhenSent;
        }
    }

    /// <inheritdoc />
    public TurnInterrupt Interrupt()
    {
        lock (gate)
        {
            switch (state)
            {
                case TurnState.Sending:
                    interruptWhenSent = true;
                    return TurnInterrupt.Later;
                case TurnState.Running or TurnState.Interrupted:
                    state = TurnState.Interrupted;
                    return TurnInterrupt.Now;
                default:
                    return TurnInterrupt.Nothing;
            }
        }
    }

    /// <inheritdoc />
    public async Task<TurnInput?> Add(string? id, string? name = null, string? work = null, bool isDiscardable = false, CancellationToken cancellation = default)
    {
        Task taken;

        lock (gate)
        {
            if (state != TurnState.Sending || !takesInput)
            {
                return Take(id, name, work, isDiscardable);
            }

            taken = sending.Task;
        }

        await taken.WaitAsync(cancellation);

        lock (gate)
        {
            return Take(id, name, work, isDiscardable);
        }
    }

    /// <inheritdoc />
    public void Accept(TurnInput input, string? name = null)
    {
        lock (gate)
        {
            input.Name = name ?? input.Name;
            input.Resolve(true);
        }
    }

    /// <inheritdoc />
    public void Drop(TurnInput input)
    {
        lock (gate)
        {
            added.Remove(input);
            input.Resolve(false);
        }
    }

    /// <inheritdoc />
    public string? Record(string? name)
    {
        lock (gate)
        {
            if (!isPromptRead && (name is null || name == promptName))
            {
                isPromptRead = true;
                return promptId;
            }

            if ((name is null ? added.FirstOrDefault() : added.Find(input => input.Name == name)) is { } recorded)
            {
                added.Remove(recorded);
                recorded.Resolve(true);
                return recorded.Id;
            }

            if (name is not null)
            {
                early.Add(name);
            }

            return null;
        }
    }

    /// <inheritdoc />
    public async Task<(IReadOnlyList<string> Recorded, IReadOnlyList<string> Held)> Settle()
    {
        Task[] answers;

        lock (gate)
        {
            takesInput = false;
            answers = [.. added.Select(input => input.Answer)];
        }

        await Task.WhenAll(answers);

        lock (gate)
        {
            string[] recorded = [.. added.Where(IsEarly).Select(input => input.Id).OfType<string>()];
            string[] held = [.. added.Where(input => !IsEarly(input)).Select(input => input.Name).OfType<string>()];
            added.RemoveAll(IsEarly);
            return (recorded, held);
        }
    }

    /// <inheritdoc />
    public bool Complete(bool awaitsInput = false, bool alsoInterrupted = true)
    {
        lock (gate)
        {
            if (awaitsInput && added.Exists(input => !input.IsDiscardable) && (alsoInterrupted || state != TurnState.Interrupted))
            {
                return false;
            }

            state = TurnState.Done;
            sending.TrySetResult();
            return true;
        }
    }

    /// <inheritdoc />
    public void End()
    {
        lock (gate)
        {
            isAbandoned |= state != TurnState.Done;
            state = TurnState.Done;
            sending.TrySetResult();
            Forget();
        }
    }

    private TurnInput? Take(string? id, string? name, string? work, bool isDiscardable)
    {
        if (state != TurnState.Running || !takesInput || (work is not null && work != promptId))
        {
            return null;
        }

        TurnInput input = new(id) { Name = name, IsDiscardable = isDiscardable };
        added.Add(input);
        return input;
    }

    private bool IsEarly(TurnInput input)
        => input.Name is not null && early.Contains(input.Name);

    private void Forget()
    {
        added.ForEach(input => input.Resolve(false));
        added.Clear();
        early.Clear();
    }
}
