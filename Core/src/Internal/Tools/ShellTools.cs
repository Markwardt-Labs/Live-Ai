namespace Markwardt.LiveAi;

/// <summary>
/// Builds the tool that runs shell commands.
/// </summary>
internal interface IShellTools
{
    /// <summary>
    /// Builds the tool that runs shell commands on this machine.
    /// </summary>
    /// <param name="workingFolder">The folder commands start in unless the AI names another.</param>
    /// <param name="tasks">The background tasks of the session, which a command started in the background becomes one of.</param>
    /// <returns>The tool.</returns>
    PromptTool Create(string workingFolder, IPromptTasks tasks);
}

/// <inheritdoc />
internal sealed class ShellTools : IShellTools
{
    private readonly int shellDefaultSeconds = 120;

    private readonly int shellMaxSeconds = 3600;

    private readonly int backgroundDefaultSeconds = 3600;

    private readonly int backgroundMaxSeconds = 86400;

    /// <summary>
    /// Gets how long a command's output is read after the command itself ended, for a background process that keeps the pipes open: it is waited for no longer than this.
    /// </summary>
    public TimeSpan PipeGrace { get; init; } = TimeSpan.FromSeconds(2);

    /// <inheritdoc />
    public PromptTool Create(string workingFolder, IPromptTasks tasks)
        => PromptTool.Create(LibraryToolNames.Shell, $"Runs a shell command on the local machine, with the full rights of the user this program runs as, and returns its output (standard output and standard error together) followed by its exit code. The command runs with /bin/sh -c (cmd /c on Windows). It starts in the workspace unless working_directory is given, so use absolute paths or working_directory. The environment variable LIVEAI_TEMP holds the path of the folder the file tools call {PromptStorageNames.Temp}, for data that is wanted only for a while: in a command write $LIVEAI_TEMP (%LIVEAI_TEMP% on Windows), never {PromptStorageNames.Temp}, which would be another folder, in the workspace. Standard input is empty, so a command that waits for input ends at once. A command is stopped after timeout_seconds (default {shellDefaultSeconds}, at most {shellMaxSeconds}), what a command leaves running (server &) is ended when the session closes, and very long output is cut. Set background to true for a command that takes long: the call returns a task identifier at once and the command keeps running (timeout_seconds then defaults to {backgroundDefaultSeconds}, at most {backgroundMaxSeconds}), so you can go on with other work and write status updates meanwhile; follow it with {LibraryToolNames.TaskWait}, {LibraryToolNames.TaskOutput} and {LibraryToolNames.TaskStop}.", ToolJson.Default.ShellInput, null, (input, call, cancellation) => RunShell(workingFolder, input, tasks, call.Output, cancellation));

    private async Task<string> RunShell(string workingFolder, ShellInput input, IPromptTasks tasks, IProgress<string> live, CancellationToken cancellation = default)
    {
        string folder = input.WorkingDirectory is { Length: > 0 } ? input.WorkingDirectory : workingFolder;

        if (input.Background == true)
        {
            return tasks.StartCommand(folder, input.Command, Math.Clamp(input.TimeoutSeconds ?? backgroundDefaultSeconds, 1, backgroundMaxSeconds), workingFolder);
        }

        int seconds = Math.Clamp(input.TimeoutSeconds ?? shellDefaultSeconds, 1, shellMaxSeconds);
        using ICommandHold hold = tasks.Hold();
        ShellProcess shell = new(() => tasks.Starter, tasks.Variables);
        using IShellCommand command = shell.Start(folder, input.Command, workingFolder, hold.TempFolder);
        ShellOutput output = new();
        Task readers = shell.Read(command.Process, output, live);
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        bool timedOut = false;

        try
        {
            await command.Process.WaitForExitAsync(timeout.Token);
            tasks.Keep(command.Group);
        }
        catch (OperationCanceledException)
        {
            command.Stop();

            if (cancellation.IsCancellationRequested)
            {
                throw;
            }

            timedOut = true;
        }

        await Task.WhenAny(readers, Task.Delay(PipeGrace, CancellationToken.None));
        string text = output.ToString().TrimEnd('\r', '\n');
        string status = timedOut ? $"(timed out after {seconds} seconds and stopped)" : $"(exit code {command.Process.ExitCode})";
        return text.Length == 0 ? status : $"{text}\n{status}";
    }

    /// <summary>
    /// The arguments of the tool that runs a shell command.
    /// </summary>
    /// <param name="Command">The command line.</param>
    /// <param name="WorkingDirectory">The folder to run in, or <see langword="null" /> for the workspace.</param>
    /// <param name="TimeoutSeconds">How long the command may run, or <see langword="null" /> for the default.</param>
    /// <param name="Background">Whether the command runs as a background task, which the call does not wait for.</param>
    internal sealed record ShellInput(string Command, [property: JsonPropertyName("working_directory")] string? WorkingDirectory = null, [property: JsonPropertyName("timeout_seconds")] int? TimeoutSeconds = null, bool? Background = null);
}
