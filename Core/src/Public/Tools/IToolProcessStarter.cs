namespace Markwardt.LiveAi;

/// <summary>
/// Starts the processes of the shell tool and of background tasks, so that a caller can run them somewhere other than the machine of the library, such as in a virtual machine that fences the AI in.
/// </summary>
/// <remarks>
/// The library keeps the commands it starts itself apart from the program, so that one that signals its process group or its parent, such as <c>kill 0</c>, does not end the program. It uses the process a starter returns as it is, so a starter that runs commands on the same machine has to do that itself, for example with <c>setsid</c>.
/// </remarks>
public interface IToolProcessStarter
{
    /// <summary>
    /// Starts a shell command.
    /// </summary>
    /// <param name="workspaceFolder">The workspace folder of the session, as the library knows it, which tells the starter whose command it is.</param>
    /// <param name="workingFolder">The folder the command is asked to run in: the workspace folder, or any other folder the AI named, which the starter maps to where the command runs.</param>
    /// <param name="command">The command line, for a POSIX shell.</param>
    /// <param name="tempFolder">The temporary folder of the session on this computer, which is outside the workspace, or <see langword="null" /> when there is none. The AI is told to find it in the environment variable <c>LIVEAI_TEMP</c>, so a starter that runs commands elsewhere makes the folder available there (a mount, for example) and sets the variable to its path there; one that runs them on this computer sets it to this path.</param>
    /// <returns>The running process, with its standard input, output and error redirected as for any command the tool starts; the library closes the input.</returns>
    /// <exception cref="InvalidOperationException">The command could not be started.</exception>
    Process Start(string workspaceFolder, string workingFolder, string command, string? tempFolder);

    /// <summary>
    /// Tells whether the content of a workspace folder is written by an AI that is confined, so that it must not be trusted as configuration of the tool that runs on this computer.
    /// </summary>
    /// <param name="workspaceFolder">The workspace folder.</param>
    /// <returns><see langword="true" /> to ignore project settings, hooks and memory files found in the folder; this is honored by the Claude Code engine only.</returns>
    bool Confines(string workspaceFolder) => false;
}
