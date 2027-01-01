namespace Markwardt.LiveAi;

/// <summary>
/// Starts requests on an executor: checks the options of a request, turns the input into a run, and follows what the AI produces.
/// </summary>
internal interface IPromptRequester
{
    /// <summary>
    /// Starts a prompt.
    /// </summary>
    /// <param name="input">The prompt.</param>
    /// <param name="options">How to run it.</param>
    /// <param name="cancellation">Ends the work in progress.</param>
    /// <returns>The work.</returns>
    /// <exception cref="ArgumentException">The input or an option is not allowed.</exception>
    /// <exception cref="PromptException">The prompt cannot be taken on now.</exception>
    PromptWork Start(string input, PromptRequestOptions options, CancellationToken cancellation = default);

    /// <summary>
    /// Sends a prompt, waits for the AI to finish it and returns its answer.
    /// </summary>
    /// <param name="input">The prompt.</param>
    /// <param name="options">How to run it.</param>
    /// <param name="cancellation">Ends the work in progress.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="PromptException">The work failed or was interrupted. What the AI had written until then is its <see cref="PromptException.Output" />.</exception>
    Task<string> Request(string input, PromptRequestOptions options, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="executor">Runs the prompts.</param>
/// <param name="closing">Is cancelled when the session is ended at once.</param>
internal sealed class PromptRequester(IPromptExecutor executor, CancellationToken closing = default) : IPromptRequester
{
    private readonly IPromptSchema schemas = new PromptSchema();

    /// <inheritdoc />
    public PromptWork Start(string input, PromptRequestOptions options, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);
        Check(options);
        JsonElement? schema = Narrowed(options);
        string id = Guid.NewGuid().ToString("N");
        PromptWork work = new(id, schema is not null, cancellation);
        PromptRun run = new()
        {
            Id = id,
            Text = input,
            Attachments = options.Attachments,
            Notes = options.Notes,
            Schema = schema,
            Mode = options.Mode,
            Model = options.Model,
            Effort = options.Effort,
            Aside = work.Add
        };

        try
        {
            _ = Follow(work, executor.Execute(run, work.Token));
            return work;
        }
        catch (Exception exception)
        {
            work.Finish(exception);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<string> Request(string input, PromptRequestOptions options, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        return await Start(input, options, cancellation).Answer(cancellation);
    }

    private async Task Follow(PromptWork work, IAsyncEnumerable<PromptEvent> events)
    {
        Exception? failure = null;

        try
        {
            await foreach (PromptEvent happened in events.WithCancellation(work.Token))
            {
                work.Add(happened);
            }
        }
        catch (Exception exception)
        {
            failure = exception.Reported(closing.IsCancellationRequested, work.Token);
        }

        work.Finish(failure);
    }

    private void Check(PromptRequestOptions options)
    {
        foreach (string note in options.Notes)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(note, nameof(options));
        }

        if (!Enum.IsDefined(options.Mode))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Mode, "The mode is not a defined value.");
        }

        if (options.Mode == PromptRequestMode.Mixed && (options.Model ?? (object?)options.Effort) is not null)
        {
            throw new ArgumentException("A mixed request joins other work, which keeps its model and effort. Ask it in another mode to choose them.", nameof(options));
        }
    }

    private JsonElement? Narrowed(PromptRequestOptions options)
    {
        if (options.AllowedValues is not { Count: > 0 } allowed)
        {
            return options.Schema;
        }

        if (options.Schema is not { } schema)
        {
            throw new ArgumentException("Values can only be allowed for an answer that follows a schema.", nameof(options));
        }

        schemas.Check(schema);
        return schemas.Narrow(schema, allowed);
    }
}
