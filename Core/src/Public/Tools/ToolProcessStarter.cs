namespace Markwardt.LiveAi;

/// <summary>
/// Starts the processes of the shell tool and of background tasks, so that a caller can run them somewhere other than the machine of the library, such as in a virtual machine that fences the AI in.
/// </summary>
/// <remarks>
/// The library keeps the commands it starts itself apart from the program, so that one that signals its process group or its parent, such as <c>kill 0</c>, does not end the program. It uses the process a starter returns as it is, so a starter that runs commands on the same machine has to do that itself, for example with <c>setsid</c>. To stop a command it kills that process and the processes below it; what a finished command leaves running is up to the starter.
/// </remarks>
public interface IToolProcessStarter
{
    /// <summary>
    /// Starts a shell command.
    /// </summary>
    /// <param name="command">The command, and where it is to run.</param>
    /// <returns>The running process, with its standard input, output and error redirected. The library closes the input: at once for a command of the AI, and for the program of <see cref="PromptEnvironment.FileToolCommand" /> after it was given its work, so a starter must pass the input on.</returns>
    /// <exception cref="InvalidOperationException">The command could not be started.</exception>
    Process Start(PromptToolCommand command);

    /// <summary>
    /// Tells whether the content of a workspace folder is written by an AI that is confined, so that it must not be trusted as configuration of the tool that runs on this computer.
    /// </summary>
    /// <param name="workspaceFolder">The workspace folder.</param>
    /// <returns><see langword="true" /> to ignore project settings, hooks and memory files found in the folder, whichever tool the session runs on; only its instruction files are read.</returns>
    bool Confines(string workspaceFolder) => false;
}
