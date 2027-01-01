namespace Markwardt.LiveAi;

/// <summary>
/// Builds the tools that hand tasks to helpers and follow what runs in the background.
/// </summary>
internal interface ITaskTools
{
    /// <summary>
    /// Builds the tool that hands a task to a helper AI.
    /// </summary>
    /// <param name="run">Runs a task in a helper and returns what it answered, from the task, whether the helper is given the conversation so far, and the name of the chosen helper or <see langword="null" />.</param>
    /// <param name="tasks">The background tasks of the session, which a task handed over in the background becomes one of.</param>
    /// <param name="helpers">The helpers the AI can choose by name, of which it is shown the names and descriptions.</param>
    /// <param name="isChoiceRequired">Whether the AI has to name one.</param>
    /// <returns>The tool.</returns>
    PromptTool CreateDelegate(Func<string, bool, string?, CancellationToken, Task<string>> run, IPromptTasks tasks, IReadOnlyList<PromptHelper> helpers, bool isChoiceRequired);

    /// <summary>
    /// Builds the tools with which the AI waits for, reads and stops its background tasks.
    /// </summary>
    /// <param name="tasks">The background tasks of the session.</param>
    /// <returns>The tools.</returns>
    PromptTool[] CreateFollowing(IPromptTasks tasks);
}

/// <inheritdoc />
internal sealed class TaskTools : ITaskTools
{
    /// <inheritdoc />
    public PromptTool CreateDelegate(Func<string, bool, string?, CancellationToken, Task<string>> run, IPromptTasks tasks, IReadOnlyList<PromptHelper> helpers, bool isChoiceRequired)
    {
        string description = $"Hands a self-contained task to a helper AI that works with the same tools and returns what it found or did, so that the details stay out of your own conversation. Describe the task completely: by default the helper knows nothing of this conversation (set share_context to true to give it the conversation up to your last turn and the request you are working on now, which costs more). It is good for research, a long search through files, or a job that can be checked on its own. The call returns when the helper is done, which takes as long as the task does; set background to true to get a task identifier at once instead, go on with other work meanwhile, and follow the helper with {LibraryToolNames.TaskWait}, {LibraryToolNames.TaskOutput} and {LibraryToolNames.TaskStop}. Several helpers run at once (three at most; more wait for a place), and a helper cannot hand tasks on to another.";
        PromptTool tool = PromptTool.Library(ToolJson.Default.DelegateInput, LibraryToolNames.Delegate, description, (input, cancellation) => Delegated(run, tasks, input, cancellation));

        JsonObject schema = JsonNode.Parse(tool.InputSchema.GetRawText())!.AsObject();
        schema["properties"]!.AsObject().Remove("helper");

        if (helpers.Count == 0)
        {
            return tool with { InputSchema = PromptJson.Element(schema) };
        }

        schema["properties"]!.AsObject()["helper"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. helpers.Select(helper => (JsonNode?)JsonValue.Create(helper.Name))]) };

        if (isChoiceRequired)
        {
            JsonArray required = schema["required"] as JsonArray ?? [];
            required.Add((JsonNode)"helper");
            schema["required"] = required.DeepClone();
        }

        string choice = isChoiceRequired ? "Set helper to the name of one of these" : "Set helper to the name of one of these, or leave it out for a helper with your own model";
        string listed = string.Concat(helpers.Select(helper => $"\n- {helper.Name}: {helper.Description}"));

        return tool with { Description = $"{description} {choice}. With share_context, a helper that runs on another provider than you is given a summary of the conversation instead of the conversation itself.{listed}", InputSchema = PromptJson.Element(schema) };
    }

    /// <inheritdoc />
    public PromptTool[] CreateFollowing(IPromptTasks tasks)
        =>
        [
            PromptTool.Library(ToolJson.Default.TaskWaitInput, LibraryToolNames.TaskWait, $"Waits for the background tasks you started (with background set on {LibraryToolNames.Shell} or {LibraryToolNames.Delegate}) and reports them. It returns as soon as one of the tasks it watches has ended, with its result, or when timeout_seconds are over (default 60, at most 3600), with how long each running task has run and its latest output. Use it in place of idling: wait for about the interval at which you owe the user a status update, write that update as a normal message, then wait again. Without task_ids it watches every task. A task that ended is reported once. With timeout_seconds 0 it only reports. Do not reply until every task has ended.", async (input, cancellation) => await tasks.Wait(input.TaskIds, input.TimeoutSeconds ?? 60, cancellation)),
            PromptTool.Library(ToolJson.Default.TaskOutputInput, LibraryToolNames.TaskOutput, "Reads the latest output of a background command (not of a helper, which has none before it ends), without waiting.", (input, _) => Task.FromResult(tasks.Output(input.TaskId, input.Lines ?? 50))),
            PromptTool.Library(ToolJson.Default.TaskStopInput, LibraryToolNames.TaskStop, "Stops a background task, a command and everything it started, or a helper.", (input, _) => Task.FromResult(tasks.Stop(input.TaskId)))
        ];

    private async Task<string> Delegated(Func<string, bool, string?, CancellationToken, Task<string>> run, IPromptTasks tasks, DelegateInput input, CancellationToken cancellation)
    {
        if (string.IsNullOrWhiteSpace(input.Task))
        {
            throw new InvalidOperationException("Describe the task to delegate.");
        }

        string task = input.Task.Trim();
        bool share = input.ShareContext ?? false;
        string? helper = string.IsNullOrWhiteSpace(input.Helper) ? null : input.Helper.Trim();
        return input.Background == true ? tasks.StartHelper(task, token => run(task, share, helper, token)) : await run(task, share, helper, cancellation);
    }

    /// <summary>
    /// The arguments of the tool that hands a task to a helper.
    /// </summary>
    /// <param name="Task">The task, described completely.</param>
    /// <param name="ShareContext">Whether the helper is given the conversation so far.</param>
    /// <param name="Background">Whether the helper runs as a background task, which the call does not wait for.</param>
    /// <param name="Helper">The name of the chosen helper, or <see langword="null" />. It is part of the schema only when there are helpers to choose from.</param>
    internal sealed record DelegateInput(string Task, [property: JsonPropertyName("share_context")] bool? ShareContext = null, bool? Background = null, string? Helper = null);

    /// <summary>
    /// The arguments of the tool that waits for background tasks.
    /// </summary>
    /// <param name="TaskIds">The tasks to watch, or <see langword="null" /> for all of them.</param>
    /// <param name="TimeoutSeconds">How long to wait at most, or <see langword="null" /> for the default.</param>
    internal sealed record TaskWaitInput([property: JsonPropertyName("task_ids")] List<string>? TaskIds = null, [property: JsonPropertyName("timeout_seconds")] int? TimeoutSeconds = null);

    /// <summary>
    /// The arguments of the tool that reads the output of a background command.
    /// </summary>
    /// <param name="TaskId">The task.</param>
    /// <param name="Lines">How many of the last lines to read, or <see langword="null" /> for the default.</param>
    internal sealed record TaskOutputInput([property: JsonPropertyName("task_id")] string TaskId, int? Lines = null);

    /// <summary>
    /// The arguments of the tool that stops a background task.
    /// </summary>
    /// <param name="TaskId">The task.</param>
    internal sealed record TaskStopInput([property: JsonPropertyName("task_id")] string TaskId);
}
