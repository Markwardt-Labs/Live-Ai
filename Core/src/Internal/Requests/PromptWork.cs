namespace Markwardt.LiveAi;

/// <inheritdoc cref="IPromptWork" />
internal sealed class PromptWork : IPromptWork
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PromptWork" /> class.
    /// </summary>
    /// <param name="id">The identifier of the work.</param>
    /// <param name="isStructured">Whether the last message alone is the answer.</param>
    /// <param name="cancellation">Ends the work, like <see cref="Cancel" />.</param>
    public PromptWork(string id, bool isStructured, CancellationToken cancellation = default)
    {
        Id = id;
        this.isStructured = isStructured;
        source = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        Token = source.Token;
    }

    private readonly object gate = new();

    private readonly bool isStructured;

    private readonly CancellationTokenSource source;

    private readonly List<PromptEvent> events = [];

    private readonly TaskCompletionSource<PromptResult> ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private TaskCompletionSource more = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private bool isOver;

    private Exception? error;

    /// <inheritdoc />
    public string Id { get; }

    /// <summary>
    /// Gets the token that ends the work.
    /// </summary>
    public CancellationToken Token { get; }

    /// <inheritdoc />
    public Task<PromptResult> Result
    {
        get
        {
            if (!ended.Task.IsCompleted)
            {
                ToolCallScope.Waits();
            }

            return ended.Task;
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<PromptEvent> Events([EnumeratorCancellation] CancellationToken cancellation = default)
    {
        for (int index = 0; ; index++)
        {
            PromptEvent? next = null;

            while (next is null)
            {
                Task waiting;

                lock (gate)
                {
                    if (index < events.Count)
                    {
                        next = events[index];
                        continue;
                    }

                    if (isOver)
                    {
                        yield break;
                    }

                    waiting = more.Task;
                }

                ToolCallScope.Waits();
                await waiting.WaitAsync(cancellation);
            }

            yield return next;
        }
    }

    /// <inheritdoc />
    public void Cancel()
    {
        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// Adds an event of the work.
    /// </summary>
    /// <param name="happened">The event.</param>
    public void Add(PromptEvent happened)
    {
        TaskCompletionSource told;

        lock (gate)
        {
            if (isOver)
            {
                return;
            }

            events.Add(happened);
            told = more;
            more = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        told.TrySetResult();
    }

    /// <summary>
    /// Waits for the work and gives its answer.
    /// </summary>
    /// <param name="cancellation">The token the work was started with, whose cancelling is told as such.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="PromptException">The work failed or was interrupted. What the AI had written until then is its <see cref="PromptException.Output" />.</exception>
    public async Task<string> Answer(CancellationToken cancellation = default)
    {
        PromptResult result = await Result;

        if (error is OperationCanceledException)
        {
            cancellation.ThrowIfCancellationRequested();
        }

        if (error is not null)
        {
            ExceptionDispatchInfo.Throw(error);
        }

        return result.Text;
    }

    /// <summary>
    /// Ends the work.
    /// </summary>
    /// <param name="failure">What it failed with, or <see langword="null" />.</param>
    public void Finish(Exception? failure)
    {
        PromptResult result;

        lock (gate)
        {
            List<string> messages = [.. events.OfType<PromptMessageEvent>().Select(message => message.Text)];
            string text = isStructured ? messages.LastOrDefault() ?? string.Empty : string.Join("\n\n", messages);
            failure ??= events.OfType<PromptInterruptedEvent>().Any() ? PromptException.Interrupted(null) : null;
            error = failure is PromptException failed ? failed.With(text) : failure;
            PromptFailure? reason = error switch
            {
                null => null,
                PromptException known => known.Failure,
                OperationCanceledException => PromptException.Interrupted(null).Failure,
                _ => new PromptFailure { Kind = PromptFailureKind.Unknown, Message = error.Message }
            };

            result = new PromptResult
            {
                End = reason is null ? text.Length > 0 ? PromptEnd.Answered : PromptEnd.Empty : reason.Kind == PromptFailureKind.Interrupted ? PromptEnd.Interrupted : PromptEnd.Failed,
                Text = (error as PromptException)?.Output ?? text,
                LastMessage = messages.LastOrDefault(),
                Usage = events.OfType<PromptUsageEvent>().Aggregate(new PromptUsage(), (total, used) => total.Plus(used.Usage)),
                Failure = reason
            };
            isOver = true;
        }

        more.TrySetResult();
        ended.TrySetResult(result);
        source.Dispose();
    }
}
