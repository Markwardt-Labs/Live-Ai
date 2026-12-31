namespace Markwardt.LiveAi;

/// <summary>
/// Starts, reads and stops the processes of shell commands for the shell tool and for background tasks.
/// </summary>
/// <param name="starter">Gives the starter that runs the commands elsewhere, or <see langword="null" /> to run them here.</param>
internal sealed class ShellProcess(Func<IToolProcessStarter?>? starter = null)
{
    /// <summary>
    /// Starts a command with the system shell, with no input to wait for.
    /// </summary>
    /// <param name="workingFolder">The folder to run in.</param>
    /// <param name="command">The command line.</param>
    /// <param name="workspaceFolder">The workspace folder of the session, or <see langword="null" /> when it is the folder to run in.</param>
    /// <param name="tempFolder">The temporary folder of the session, which the command finds in <c>LIVEAI_TEMP</c>, or <see langword="null" /> when there is none.</param>
    /// <returns>The running process.</returns>
    /// <exception cref="InvalidOperationException">The command could not be started.</exception>
    public Process Start(string workingFolder, string command, string? workspaceFolder = null, string? tempFolder = null)
    {
        if (starter?.Invoke() is { } custom)
        {
            Process started = custom.Start(workspaceFolder ?? workingFolder, workingFolder, command, tempFolder);
            started.StandardInput.Close();
            return started;
        }

        ProcessStartInfo start = new(OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh")
        {
            WorkingDirectory = workingFolder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(OperatingSystem.IsWindows() ? "/c" : "-c");
        start.ArgumentList.Add(command);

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

        process.StandardInput.Close();
        return process;
    }

    /// <summary>
    /// Reads the standard output and error of a process into an output until both end.
    /// </summary>
    /// <param name="process">The process.</param>
    /// <param name="output">Receives the lines.</param>
    /// <returns>A task that completes when both streams end.</returns>
    public Task Read(Process process, ShellOutput output)
        => Task.WhenAll(Pump(process.StandardOutput, output), Pump(process.StandardError, output));

    /// <summary>
    /// Kills a process and everything it started, if it still runs.
    /// </summary>
    /// <param name="process">The process.</param>
    public void Stop(Process process)
    {
        try
        {
            process.Kill(true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
        }
    }

    private async Task Pump(StreamReader reader, ShellOutput output)
    {
        ShellLine line = output.Begin();
        Memory<char> buffer = new char[4096];

        for (int read = await reader.ReadAsync(buffer); read > 0; read = await reader.ReadAsync(buffer))
        {
            output.Write(line, buffer.Span[..read]);
        }

        output.End(line);
    }
}
