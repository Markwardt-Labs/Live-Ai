namespace Markwardt.LiveAi;

/// <summary>
/// Starts and reads the processes of shell commands for the shell tool and for background tasks.
/// </summary>
/// <param name="starter">Gives the starter that runs the commands elsewhere, or <see langword="null" /> to run them here.</param>
/// <param name="variables">What the commands have besides the variables of this program, or not where the value is <see langword="null" />.</param>
internal sealed class ShellProcess(Func<IToolProcessStarter?>? starter = null, IReadOnlyDictionary<string, string?>? variables = null)
{
    /// <summary>
    /// Starts a command with the system shell, with no input to wait for unless it is to have one.
    /// </summary>
    /// <param name="workingFolder">The folder to run in.</param>
    /// <param name="command">The command line.</param>
    /// <param name="workspaceFolder">The workspace folder of the session, or <see langword="null" /> when it is the folder to run in.</param>
    /// <param name="tempFolder">The temporary folder of the session, which the command finds in <c>LIVEAI_TEMP</c>, or <see langword="null" /> when there is none.</param>
    /// <param name="hasInput">Whether the input of the command is left open, for the caller to write to and close.</param>
    /// <returns>The running command.</returns>
    /// <exception cref="InvalidOperationException">The command could not be started.</exception>
    public IShellCommand Start(string workingFolder, string command, string? workspaceFolder = null, string? tempFolder = null, bool hasInput = false)
    {
        if (starter?.Invoke() is { } custom)
        {
            Process started = custom.Start(new PromptToolCommand { WorkspaceFolder = workspaceFolder ?? workingFolder, WorkingFolder = workingFolder, Command = command, TempFolder = tempFolder, Variables = variables ?? FrozenDictionary<string, string?>.Empty });

            if (!hasInput)
            {
                started.StandardInput.Close();
            }

            return new ShellCommand(started);
        }

        string leader = Path.Combine(Path.GetTempPath(), $"liveai-{Guid.NewGuid():N}.pid");
        ProcessStartInfo start = new(OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : "/bin/sh")
        {
            WorkingDirectory = workingFolder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        if (OperatingSystem.IsWindows())
        {
            // cmd takes what is between the outer quotes as it is, and does not know the escapes an argument list is written with.
            start.Arguments = $"/d /s /c \"{command}\"";
        }
        else
        {
            // The shell leads the group the command runs in, and tells its number before it becomes the shell of the command.
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("{ echo $$ >\"$1\"; } 2>/dev/null; exec /bin/sh -c \"$0\"");
            start.ArgumentList.Add(command);
            start.ArgumentList.Add(leader);
        }

        if (variables is not null)
        {
            start.Give(variables);
        }

        // One that is inherited, such as from a session that runs this program, belongs to someone else.
        if (tempFolder is null)
        {
            start.Environment.Remove("LIVEAI_TEMP");
        }
        else
        {
            start.Environment["LIVEAI_TEMP"] = tempFolder;
        }

        Process process = new() { StartInfo = start.Apart() };

        try
        {
            process.Start();
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            process.Dispose();
            throw new InvalidOperationException($"The command could not be started: {exception.Message}");
        }

        ProcessGroup group = new(leader);
        group.Add(process);

        if (!hasInput)
        {
            process.StandardInput.Close();
        }

        return new ShellCommand(process, group);
    }

    /// <summary>
    /// Reads the standard output and error of a process into an output until both end.
    /// </summary>
    /// <param name="process">The process.</param>
    /// <param name="output">Receives the lines.</param>
    /// <param name="live">Receives what is read as it comes, or <see langword="null" /> when nobody does.</param>
    /// <returns>A task that completes when both streams end.</returns>
    public Task Read(Process process, ShellOutput output, IProgress<string>? live = null)
        => Task.WhenAll(Pump(process.StandardOutput, output, live), Pump(process.StandardError, output, live));

    /// <summary>
    /// Reads the standard error of a process into an output until it ends.
    /// </summary>
    /// <param name="process">The process.</param>
    /// <param name="output">Receives the lines.</param>
    /// <returns>A task that completes when the stream ends.</returns>
    public Task ReadErrors(Process process, ShellOutput output)
        => Pump(process.StandardError, output);

    private async Task Pump(StreamReader reader, ShellOutput output, IProgress<string>? live = null)
    {
        ShellLine line = output.Begin();
        Memory<char> buffer = new char[4096];

        for (int read = await reader.ReadAsync(buffer); read > 0; read = await reader.ReadAsync(buffer))
        {
            output.Write(line, buffer.Span[..read]);
            live?.Report(new string(buffer.Span[..read]));
        }

        output.End(line);
    }
}
