namespace Markwardt.LiveAi;

/// <summary>
/// The command line tools the library drives, as programs on this machine (<see cref="IPrompter.Tools" />).
/// </summary>
public interface IPromptTools
{
    /// <summary>
    /// Finds the program of a tool: the command of the environment (<see cref="PromptEnvironment.ClaudeCommand" /> and so on), or else where the tool's installer and the usual package managers put it, which may not be on the <c>PATH</c> of the application. Put the path in the environment to have the sessions use it.
    /// </summary>
    /// <param name="provider">Whose tool, where <see cref="PromptProvider.Local" /> is OpenCode.</param>
    /// <returns>The full path, or <see langword="null" /> when it is not found.</returns>
    string? Find(PromptProvider provider);

    /// <summary>
    /// Installs the newest version of a tool for the current user the way its maker says, which downloads the maker's script and runs it. Nothing else in the library does that. A tool that is there is updated.
    /// </summary>
    /// <param name="provider">Whose tool, where <see cref="PromptProvider.Local" /> is OpenCode.</param>
    /// <param name="progress">Told each line the installer writes, or <see langword="null" />.</param>
    /// <param name="cancellation">Ends the installer.</param>
    /// <returns>The full path of the program, for the environment.</returns>
    /// <exception cref="PromptException">The installer could not be downloaded or failed, or the tool is not found afterwards.</exception>
    Task<string> Install(PromptProvider provider, IProgress<string>? progress = null, CancellationToken cancellation = default);
}
