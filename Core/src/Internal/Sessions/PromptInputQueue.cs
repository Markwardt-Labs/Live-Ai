namespace Markwardt.LiveAi;

/// <summary>
/// The input of a session: what waits for the AI, what the running work was given, and the notes that go along. It knows whether the session waits, works or responds, since that is what decides where input goes, and starts work when there is input and nothing runs.
/// </summary>
internal interface IPromptInputQueue
{
    /// <summary>
    /// Gets what the session is doing.
    /// </summary>
    PromptSessionState State { get; }

    /// <summary>
    /// Begins a direct request, during which no input is given to the work.
    /// </summary>
    /// <param name="notes">The notes that go with the request.</param>
    /// <param name="check">Throws when the request cannot be asked, in which case nothing is begun.</param>
    /// <exception cref="PromptException">The session is not waiting.</exception>
    /// <exception cref="PromptException">The queue is closed.</exception>
    void BeginRequest(IReadOnlyList<string> notes, Action check);

    /// <summary>
    /// Lets a request wait for its turn, which comes after what waits already. It is a direct request from then on, which the caller ends with <see cref="EndRequest" />.
    /// </summary>
    /// <param name="notes">The notes that go with the request.</param>
    /// <param name="check">Throws when the request cannot be asked, in which case it does not wait.</param>
    /// <param name="cancellation">Takes the request out while it waits.</param>
    /// <returns>A task that completes when the turn has come, and fails when the request was taken out, in which case there is nothing to end.</returns>
    /// <exception cref="PromptException">The queue is closed.</exception>
    Task QueueRequest(IReadOnlyList<string> notes, Action check, CancellationToken cancellation = default);

    /// <summary>
    /// Ends the direct request and starts what waits.
    /// </summary>
    void EndRequest();

    /// <summary>
    /// Gives input to the AI at once: into the work it is doing when its process takes it, and otherwise as input that waits for the next piece of work. During a direct request it waits for the work after it.
    /// </summary>
    /// <param name="input">The input.</param>
    /// <param name="cancellation">Cancels the delivery.</param>
    /// <returns>A task that completes when the input was written to the running process, or was queued for the next work, which is before the AI acts on it.</returns>
    /// <exception cref="PromptException">A direct request runs and the input asks for an answer, which only the work it is mixed into gives, or work runs and the input asks for a model of its own.</exception>
    /// <exception cref="PromptException">The queue is closed.</exception>
    Task Deliver(PromptQueuedInput input, CancellationToken cancellation = default);

    /// <summary>
    /// Sends the running work a note of the library's own, when it takes input and no earlier note waits. It is best effort: the note is never queued or given again.
    /// </summary>
    /// <param name="note">The note.</param>
    /// <param name="cancellation">A token to cancel the sending.</param>
    /// <returns>A task that completes when the note was sent or left out.</returns>
    Task Remind(string note, CancellationToken cancellation = default);

    /// <summary>
    /// Starts work with what the AI did not hear of its background tasks, when nothing runs.
    /// </summary>
    void FollowUp();

    /// <summary>
    /// Takes the notes that wait for the work that starts. They wait again when it ends before <see cref="NotesArrived" />.
    /// </summary>
    /// <returns>The notes.</returns>
    IReadOnlyList<string> TakeNotes();

    /// <summary>
    /// Forgets the notes that were taken, as the AI has them.
    /// </summary>
    void NotesArrived();

    /// <summary>
    /// Lets input into the work a process is about to begin, and joins to its prompt what arrived since the work started.
    /// </summary>
    /// <param name="process">The process.</param>
    /// <param name="engine">The tool of the process.</param>
    /// <param name="prompt">The prompt of the work.</param>
    /// <returns>The prompt with the joined input.</returns>
    PromptInput Attach(IPromptProcess process, IPromptEngine engine, PromptInput prompt);

    /// <summary>
    /// Lets input into another process that does the work in place of the attached one.
    /// </summary>
    /// <param name="process">The process.</param>
    void Reattach(IPromptProcess process);

    /// <summary>
    /// Lets no more input into the process.
    /// </summary>
    void Detach();

    /// <summary>
    /// Takes that the tool has recorded input that was given to its process, which is not given again then.
    /// </summary>
    /// <param name="id">The identifier the process was given the input with.</param>
    void Recorded(string id);

    /// <summary>
    /// Ends a piece of work: what was given to its process and never recorded waits again, ahead of what came after it.
    /// </summary>
    void EndWork();

    /// <summary>
    /// Drops what waits, whose requests fail as interrupted, and starts no more work until <see cref="Resume" />. What comes meanwhile waits for that. The caller ends the work that runs.
    /// </summary>
    void Halt();

    /// <summary>
    /// Ends a <see cref="Halt" /> and starts what came meanwhile.
    /// </summary>
    void Resume();

    /// <summary>
    /// Waits until nothing runs.
    /// </summary>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes when the session is waiting.</returns>
    Task Idle(CancellationToken cancellation = default);

    /// <summary>
    /// Takes no more input, and waits until the work that runs and what waits have ended.
    /// </summary>
    /// <param name="cancellation">Cancels the wait. No input is taken afterwards either.</param>
    /// <returns>A task that completes when the session is waiting.</returns>
    Task End(CancellationToken cancellation = default);

    /// <summary>
    /// Takes no more input and starts no more work. What waits is dropped.
    /// </summary>
    void Close();

    /// <summary>
    /// Waits until the work of the closed queue has ended and fails the requests that were not answered.
    /// </summary>
    /// <returns>A task that completes when no work runs.</returns>
    Task Finish();
}

/// <inheritdoc />
/// <param name="answers">The requests that are mixed into the work.</param>
/// <param name="entered">Is told of each state in order. It is called under the lock of the queue, so it does not wait for anything.</param>
/// <param name="steered">Is told whether a process took the input it was given.</param>
/// <param name="followUp">Takes what the AI did not hear of its background tasks, or gives <see langword="null" /> when there is nothing or it is not to be told.</param>
/// <param name="work">Runs a prompt and gives what the requests in it that were not answered fail with (its failure, or that it was interrupted), or <see langword="null" />. It does not throw.</param>
/// <param name="images">Saves the images among the attachments of input sent into running work and gives the notes about them, or <see langword="null" /> to save none.</param>
internal sealed class PromptInputQueue(IPromptAnswers answers, Action<PromptSessionState> entered, Action<bool> steered, Func<PromptQueuedInput?> followUp, Func<PromptRun, Task<Exception?>> work, Func<IReadOnlyList<PromptAttachment>, CancellationToken, Task<IReadOnlyList<string>>>? images = null) : IPromptInputQueue
{
    private readonly object gate = new();

    private readonly List<PromptQueuedInput> queued = [];

    // What waited already when the running work began, and is not joined to it.
    private readonly HashSet<PromptQueuedInput> standing = new(ReferenceEqualityComparer.Instance);

    // What came during a direct request or a halt.
    private readonly List<PromptQueuedInput> later = [];

    // What the running work was given, whose requests fail when it ends without an answer.
    private readonly List<PromptQueuedInput> delivered = [];

    private readonly List<Unread> unread = [];

    private readonly List<string> notes = [];

    private readonly List<string> notesInFlight = [];

    private PromptSessionState state = PromptSessionState.Waiting;

    private Target? target;

    private string? reminder;

    private Task pumping = Task.CompletedTask;

    private TaskCompletionSource idle = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private int halts;

    private bool isEnding;

    private bool isClosed;

    /// <inheritdoc />
    public PromptSessionState State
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
    public void BeginRequest(IReadOnlyList<string> notes, Action check)
    {
        lock (gate)
        {
            PromptException.ThrowIfClosed(isClosed || isEnding);

            if (halts > 0)
            {
                throw PromptException.Busy("The session is being stopped. Wait for it, or ask in another mode.");
            }

            if (state != PromptSessionState.Waiting)
            {
                throw PromptException.Busy($"A request can only be asked directly while the session is waiting, and it is {state.ToString().ToLowerInvariant()}. Wait for it, or ask in another mode.");
            }

            check();
            this.notes.AddRange(notes);
            Enter(PromptSessionState.Responding);
        }
    }

    /// <inheritdoc />
    public Task QueueRequest(IReadOnlyList<string> notes, Action check, CancellationToken cancellation = default)
    {
        TaskCompletionSource begun = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PromptQueuedInput request = new(string.Empty, [], null, notes) { Turn = begun };

        lock (gate)
        {
            PromptException.ThrowIfClosed(isClosed || isEnding);
            check();

            if (state == PromptSessionState.Responding || halts > 0)
            {
                later.Add(request);
            }
            else
            {
                queued.Add(request);
                Go();
            }
        }

        return Begun(request, begun.Task, cancellation);
    }

    /// <inheritdoc />
    public void EndRequest()
    {
        lock (gate)
        {
            delivered.Clear();
            Enter(PromptSessionState.Waiting);

            if (halts == 0)
            {
                queued.AddRange(later);
                later.Clear();
                QueueFollowUp();
                Go();
            }
        }
    }

    /// <inheritdoc />
    public async Task Deliver(PromptQueuedInput input, CancellationToken cancellation = default)
    {
        Target running;
        Unread given;

        lock (gate)
        {
            PromptException.ThrowIfClosed(isClosed || isEnding);

            if (state == PromptSessionState.Responding || halts > 0)
            {
                Postpone(input);
                return;
            }

            if (input.HasModel && state == PromptSessionState.Working)
            {
                throw PromptException.Busy("The input joins the work the session is doing, which keeps its model and effort. Wait for it, or ask in another mode.");
            }

            if (target is not { } open || (open.Engine.NeedsFiles && input.Attachments.Count > 0))
            {
                queued.Add(input);
                Go();
                return;
            }

            running = open;
            given = new Unread(Guid.NewGuid().ToString(), [input], [.. notes]);
            notes.Clear();
            delivered.Add(input);
            unread.Add(given);
        }

        bool taken;

        try
        {
            (string text, IReadOnlyList<PromptAttachment> binary) = input.Attachments.Count == 0 ? (input.Text, input.Attachments) : input.Attachments.Prepare(input.Text, running.Engine);
            IReadOnlyList<string> saved = images is null || binary.Count == 0 ? [] : await images(binary, cancellation);
            taken = await running.Process.Steer(new PromptInput { Id = given.Id, Work = running.Work, Text = text, Attachments = binary, Model = running.Model, Settings = running.Settings, Notes = [.. given.Told, .. input.Notes, .. saved] }, cancellation);
        }
        catch (Exception)
        {
            lock (gate)
            {
                // When the work has ended meanwhile the input waits again already, so the caller is not told that it failed.
                if (Withdraw(given))
                {
                    notes.AddRange(input.Notes);
                    throw;
                }
            }

            return;
        }

        steered(taken);

        if (taken)
        {
            return;
        }

        lock (gate)
        {
            if (!Withdraw(given))
            {
                return;
            }

            if (halts > 0)
            {
                Drop([input], PromptException.Interrupted(null));
            }
            else if (state == PromptSessionState.Responding)
            {
                Postpone(input);
            }
            else if (!isClosed)
            {
                queued.Add(input);
                Go();
            }
        }
    }

    /// <inheritdoc />
    public async Task Remind(string note, CancellationToken cancellation = default)
    {
        Target running;
        string id;

        lock (gate)
        {
            if (isClosed || halts > 0 || reminder is not null || target is not { } open)
            {
                return;
            }

            running = open;
            id = reminder = Guid.NewGuid().ToString();
        }

        bool taken = false;

        try
        {
            taken = await running.Process.Steer(new PromptInput { Id = id, Work = running.Work, Text = string.Empty, Model = running.Model, Settings = running.Settings, Notes = [note], IsDiscardable = true }, cancellation);
        }
        catch (Exception)
        {
            // A note that cannot be sent is left out: the run of the work reports what is wrong with its process.
        }

        lock (gate)
        {
            if (reminder == id && (!taken || !running.Engine.ReadsReminders))
            {
                reminder = null;
            }
        }
    }

    /// <inheritdoc />
    public void FollowUp()
    {
        lock (gate)
        {
            if (state == PromptSessionState.Waiting && QueueFollowUp())
            {
                Go();
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<string> TakeNotes()
    {
        lock (gate)
        {
            notesInFlight.AddRange(notes);
            notes.Clear();
            return [.. notesInFlight];
        }
    }

    /// <inheritdoc />
    public void NotesArrived()
    {
        lock (gate)
        {
            notesInFlight.Clear();
        }
    }

    /// <inheritdoc />
    public PromptInput Attach(IPromptProcess process, IPromptEngine engine, PromptInput prompt)
    {
        lock (gate)
        {
            target = new Target(process, engine, prompt.Id, prompt.Model, prompt.Settings);
            List<PromptQueuedInput> joined = state == PromptSessionState.Working ? [.. queued.Where(input => input.CanJoin && input.Attachments.Count == 0 && !standing.Contains(input))] : [];

            if (joined.Count == 0)
            {
                return prompt;
            }

            queued.RemoveAll(input => joined.Any(taken => ReferenceEquals(taken, input)));
            delivered.AddRange(joined);
            unread.Add(new Unread(prompt.Id ?? string.Empty, joined, []));
            return prompt with { Text = string.Join("\n\n", [prompt.Text, .. joined.Select(input => input.Text)]), Notes = [.. prompt.Notes, .. joined.SelectMany(input => input.Notes)] };
        }
    }

    /// <inheritdoc />
    public void Reattach(IPromptProcess process)
    {
        lock (gate)
        {
            target = target is null ? null : target with { Process = process };
        }
    }

    /// <inheritdoc />
    public void Detach()
    {
        lock (gate)
        {
            target = null;
            reminder = null;
        }
    }

    /// <inheritdoc />
    public void Recorded(string id)
    {
        lock (gate)
        {
            unread.RemoveAll(given => given.Id == id);
            reminder = reminder == id ? null : reminder;
        }
    }

    /// <inheritdoc />
    public void EndWork()
    {
        lock (gate)
        {
            notes.InsertRange(0, notesInFlight);
            notesInFlight.Clear();
            List<PromptQueuedInput> again = [];

            foreach (Unread given in unread.ToList())
            {
                Withdraw(given);

                foreach (PromptQueuedInput input in given.Inputs)
                {
                    if (input.Request is null || answers.IsWaiting(input.Request))
                    {
                        again.Add(input);
                    }
                    else
                    {
                        notes.AddRange(input.Notes);
                    }
                }
            }

            unread.Clear();

            if (halts > 0)
            {
                Drop(again, PromptException.Interrupted(null));
            }
            else if (!isClosed)
            {
                queued.InsertRange(0, again);
            }
        }
    }

    /// <inheritdoc />
    public void Halt()
    {
        lock (gate)
        {
            halts++;
            List<PromptQueuedInput> dropped = [.. queued, .. later];
            queued.Clear();
            later.Clear();
            Drop(dropped, PromptException.Interrupted(null));
        }
    }

    /// <inheritdoc />
    public void Resume()
    {
        lock (gate)
        {
            if (--halts > 0 || state == PromptSessionState.Responding)
            {
                return;
            }

            queued.AddRange(later);
            later.Clear();
            Go();
        }
    }

    /// <inheritdoc />
    public async Task Idle(CancellationToken cancellation = default)
    {
        while (true)
        {
            Task waiting;

            lock (gate)
            {
                if (state == PromptSessionState.Waiting)
                {
                    return;
                }

                waiting = idle.Task;
            }

            await waiting.WaitAsync(cancellation);
        }
    }

    /// <inheritdoc />
    public Task End(CancellationToken cancellation = default)
    {
        lock (gate)
        {
            isEnding = true;
        }

        return Idle(cancellation);
    }

    /// <inheritdoc />
    public void Close()
    {
        lock (gate)
        {
            isClosed = true;

            // Mixed requests fail once the work has ended, with what it wrote.
            foreach (PromptQueuedInput request in queued.Concat(later).Where(input => input.Turn is not null))
            {
                request.Turn!.TrySetException(PromptException.Closed());
            }
        }
    }

    /// <inheritdoc />
    public async Task Finish()
    {
        Task last;

        lock (gate)
        {
            last = pumping;
        }

        await last.ContinueWith(static _ => { }, CancellationToken.None);
        answers.FailAll(PromptException.Closed());
    }

    // Keeps input for the work after the direct request that runs, or after the halt. The caller holds the lock.
    private void Postpone(PromptQueuedInput input)
    {
        if (input.Request is not null && state == PromptSessionState.Responding)
        {
            throw PromptException.Busy("The session is responding to a request, which another one cannot be mixed into. Wait for it, or ask in a fork.");
        }

        later.Add(input);
    }

    // Takes back what a process was given, with its notes, unless the end of the work already did.
    private bool Withdraw(Unread given)
    {
        lock (gate)
        {
            if (!unread.Remove(given))
            {
                return false;
            }

            delivered.RemoveAll(given.Inputs.Contains);
            notes.AddRange(given.Told);
            return true;
        }
    }

    // Waits for the turn of a request, which is taken out when it is cancelled before.
    private async Task Begun(PromptQueuedInput request, Task begun, CancellationToken cancellation)
    {
        using CancellationTokenRegistration leaving = cancellation.Register(() => Leave(request, cancellation));
        await begun;
    }

    private void Leave(PromptQueuedInput request, CancellationToken cancellation)
    {
        lock (gate)
        {
            if (queued.Remove(request) || later.Remove(request))
            {
                request.Turn!.TrySetCanceled(cancellation);
            }
        }
    }

    // Forgets input that will not run, and fails the requests it asks. The caller holds the lock.
    private void Drop(IReadOnlyList<PromptQueuedInput> dropped, Exception failure)
    {
        foreach (PromptQueuedInput input in dropped)
        {
            input.Turn?.TrySetException(failure);

            if (input.Request is { } request)
            {
                answers.Fail(request, failure);
            }
        }
    }

    // The caller holds the lock.
    private bool QueueFollowUp()
    {
        if (isClosed || isEnding || halts > 0 || followUp() is not { } input)
        {
            return false;
        }

        queued.Add(input);
        return true;
    }

    // Begins what waits, when nothing runs. The caller holds the lock.
    private void Go()
    {
        if (state != PromptSessionState.Waiting || queued.Count == 0 || isClosed || halts > 0)
        {
            return;
        }

        if (!Grant())
        {
            Enter(PromptSessionState.Working);
            pumping = Task.Run(Pump, CancellationToken.None);
        }
    }

    // Lets the request whose turn it is run. The caller holds the lock.
    private bool Grant()
    {
        if (queued[0] is not { Turn: { } turn } request)
        {
            return false;
        }

        queued.RemoveAt(0);
        delivered.Clear();
        notes.AddRange(request.Notes);
        Enter(PromptSessionState.Responding);
        turn.TrySetResult();
        return true;
    }

    // The caller holds the lock.
    private void Enter(PromptSessionState next)
    {
        state = next;
        entered(next);

        if (next == PromptSessionState.Waiting)
        {
            idle.TrySetResult();
        }
        else if (idle.Task.IsCompleted)
        {
            idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    private async Task Pump()
    {
        while (Next() is { } inputs)
        {
            Exception? failure = await work(new PromptRun { Text = string.Join("\n\n", inputs.Select(input => input.Text)), Attachments = [.. inputs.SelectMany(input => input.Attachments)], Model = inputs[0].Model, Effort = inputs[0].Effort });

            lock (gate)
            {
                foreach (string request in delivered.Select(input => input.Request).OfType<string>())
                {
                    answers.Fail(request, failure ?? PromptException.BadOutput("The AI finished its work without answering the request."));
                }

                delivered.Clear();
            }
        }
    }

    // Takes the input of the next piece of work, or ends the work when there is none or a request comes next.
    private List<PromptQueuedInput>? Next()
    {
        lock (gate)
        {
            if (queued.Count == 0)
            {
                QueueFollowUp();
            }

            if (queued.Count == 0 || isClosed || halts > 0)
            {
                queued.Clear();
                Enter(PromptSessionState.Waiting);
                return null;
            }

            if (Grant())
            {
                return null;
            }

            List<PromptQueuedInput> inputs = [queued[0]];

            // Input is given together, but only as many files as one prompt can have.
            foreach (PromptQueuedInput next in queued.Skip(1))
            {
                if (!inputs[0].CanJoin || !next.CanJoin || !((IReadOnlyList<PromptAttachment>)[.. inputs.SelectMany(input => input.Attachments), .. next.Attachments]).FitPrompt)
                {
                    break;
                }

                inputs.Add(next);
            }

            queued.RemoveRange(0, inputs.Count);
            standing.Clear();
            standing.UnionWith(queued);
            notes.AddRange(inputs.SelectMany(input => input.Notes));
            delivered.Clear();
            delivered.AddRange(inputs);
            return inputs;
        }
    }

    private sealed record Target(IPromptProcess Process, IPromptEngine Engine, string? Work, string Model, IReadOnlyDictionary<string, string> Settings);

    private sealed record Unread(string Id, IReadOnlyList<PromptQueuedInput> Inputs, IReadOnlyList<string> Told);
}
