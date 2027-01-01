namespace Markwardt.LiveAi;

/// <summary>
/// Runs one call of a tool: checks its arguments, runs the handler where the tool wants it, and brings the result into the form every provider's tool takes.
/// </summary>
internal interface IPromptToolRunner
{
    /// <summary>
    /// Reads the arguments of a call.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <param name="arguments">The arguments the AI gave.</param>
    /// <returns>The arguments as the handler gets them, and what the AI is told when they do not fit, or <see langword="null" /> when the tool can run.</returns>
    (JsonElement Arguments, PromptToolResult? Refusal) Read(PromptTool tool, JsonElement arguments);

    /// <summary>
    /// Runs the handler.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <param name="call">The call, with arguments from <see cref="Read" />.</param>
    /// <param name="showsImages">Whether the model can be shown images; otherwise the text says that one was left out.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The result, with text files in the text and only images as files. It fails as the handler does.</returns>
    Task<PromptToolResult> Run(PromptTool tool, PromptToolCall call, bool showsImages, CancellationToken cancellation = default);

    /// <summary>
    /// Tells the AI of a call that failed.
    /// </summary>
    /// <param name="exception">What ended the call.</param>
    /// <param name="cancellation">The token of the call.</param>
    /// <returns>The result.</returns>
    PromptToolResult Fail(Exception exception, CancellationToken cancellation = default);
}

/// <inheritdoc />
internal sealed class PromptToolRunner : IPromptToolRunner
{
    private readonly IPromptSchema schemas = new PromptSchema();

    private readonly ResultLimit results = new();

    private readonly int imageLimit = 5 * 1024 * 1024;

    /// <inheritdoc />
    public (JsonElement Arguments, PromptToolResult? Refusal) Read(PromptTool tool, JsonElement arguments)
    {
        (JsonElement read, string? problem) = schemas.ReadArguments(tool.InputSchema, arguments);
        return (read, problem is null ? null : new PromptToolResult { Text = results.Cut($"{tool.Name} was not run, because the arguments do not fit its input schema:\n{problem}\nCorrect them and call it again."), IsError = true });
    }

    /// <inheritdoc />
    public async Task<PromptToolResult> Run(PromptTool tool, PromptToolCall call, bool showsImages, CancellationToken cancellation = default)
        => Prepare(tool.Context is { } context ? await RunOn(context, tool, call, cancellation) : await tool.Handler(call, cancellation), showsImages);

    /// <inheritdoc />
    public PromptToolResult Fail(Exception exception, CancellationToken cancellation = default)
        => new() { Text = cancellation.IsCancellationRequested ? "The call was cancelled." : results.Cut(exception.Message), IsError = true };

    private async Task<PromptToolResult> RunOn(SynchronizationContext context, PromptTool tool, PromptToolCall call, CancellationToken cancellation)
    {
        TaskCompletionSource<Task<PromptToolResult>> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int taken = 0;

        // One that is cancelled before its turn comes is not waited for, as the turn may never come.
        await using CancellationTokenRegistration cancelling = cancellation.Register(() =>
        {
            if (Interlocked.Exchange(ref taken, 1) == 0)
            {
                started.TrySetCanceled(cancellation);
            }
        });

        context.Post(_ =>
        {
            if (Interlocked.Exchange(ref taken, 1) != 0)
            {
                return;
            }

            SynchronizationContext? before = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(context);

            try
            {
                started.SetResult(tool.Handler(call, cancellation));
            }
            catch (Exception exception)
            {
                started.SetException(exception);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(before);
            }
        }, null);

        return await await started.Task;
    }

    private PromptToolResult Prepare(PromptToolResult result, bool showsImages)
    {
        if (!result.Files.FitPrompt)
        {
            throw new InvalidOperationException("The tool gave more files than can be shown at once.");
        }

        StringBuilder text = new(result.Text);
        List<PromptAttachment> images = [];

        foreach (PromptAttachment file in result.Files)
        {
            // A model refuses an image that is named as another type than it is of.
            string type = file.Content.ToImageMediaType();

            if (type.IsImage())
            {
                if (file.Content.Length > imageLimit)
                {
                    throw new InvalidOperationException($"The tool gave the image '{file.Name}', which is larger than {imageLimit / 1024 / 1024} MB.");
                }

                if (showsImages)
                {
                    images.Add(file with { MediaType = type });
                }
                else
                {
                    text.Append(CultureInfo.InvariantCulture, $"\n\n[The image '{file.Name}' was left out, because your model cannot be shown images.]");
                }
            }
            else if (file.MediaType.IsText())
            {
                text.Append(file.ToPromptText());
            }
            else
            {
                throw new InvalidOperationException($"The tool gave the file '{file.Name}' of type '{file.MediaType}', which cannot be shown: only PNG, JPEG, GIF and WebP images and text files can.");
            }
        }

        return result with { Text = results.Cut(result.Text.Length == 0 ? text.ToString().TrimStart('\n') : text.ToString()), Files = images };
    }
}
