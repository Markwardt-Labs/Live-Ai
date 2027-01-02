namespace Markwardt.LiveAi;

/// <summary>
/// The accounts of Claude Code, Codex and GitHub Copilot (<see cref="IPrompter.Accounts" />). An account is a folder that holds a sign-in and the tool's sessions on it, so several are kept side by side; a setup names the one it is for (<see cref="ClaudeSetup.Account" />, <see cref="CodexSetup.Account" />, <see cref="CopilotSetup.Account" />). A setup that names none, or the tool's usual folder, is for the machine's own sign-in, which is only changed when the caller says so.
/// </summary>
public interface IPromptAccounts
{
    /// <summary>
    /// Reads who an account is, without sending a prompt.
    /// </summary>
    /// <param name="setup">The tool and the account. An API key in it is not looked at.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The account, or <see langword="null" /> when it is not signed in.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="setup" /> is <see langword="null" />.</exception>
    /// <exception cref="PromptException">The setup is for local models, which have no account (<see cref="PromptFailureKind.Unsupported" />), or its account is not a full path (<see cref="PromptFailureKind.Configuration" />); or the tool is missing (<see cref="PromptFailureKind.ToolMissing" />) or did not answer.</exception>
    Task<PromptAccount?> Get(PromptSetup setup, CancellationToken cancellation = default);

    /// <summary>
    /// Starts signing in to an account without a terminal, which makes its folder when there is none. An account that is signed in gets the new sign-in once it completes.
    /// </summary>
    /// <param name="setup">The tool and the account.</param>
    /// <param name="allowMachine">Whether the machine's own sign-in may be replaced, which a setup without an account stands for.</param>
    /// <param name="progress">Told each state the sign-in gets to, or <see langword="null" />.</param>
    /// <param name="cancellation">Cancels the start. What is under way is ended with <see cref="IPromptSignIn.Cancel" />.</param>
    /// <returns>The sign-in, with what the person has to do. The caller disposes it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="setup" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">The setup is for the machine's own sign-in and <paramref name="allowMachine" /> is <see langword="false" />.</exception>
    /// <exception cref="PromptException">The setup is for local models, which have no account (<see cref="PromptFailureKind.Unsupported" />), or its account is not a full path (<see cref="PromptFailureKind.Configuration" />); or the tool is missing, or could not start a sign-in.</exception>
    Task<IPromptSignIn> SignIn(PromptSetup setup, bool allowMachine = false, IProgress<PromptSignInState>? progress = null, CancellationToken cancellation = default);

    /// <summary>
    /// Signs an account out. Its sessions stay, and go on once it is signed in again. Nothing happens when it is not signed in.
    /// </summary>
    /// <param name="setup">The tool and the account.</param>
    /// <param name="allowMachine">Whether the machine's own sign-in may be ended, which a setup without an account stands for.</param>
    /// <param name="cancellation">Cancels the sign-out.</param>
    /// <returns>A task that completes once the account is signed out.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="setup" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">As for <see cref="SignIn" />.</exception>
    /// <exception cref="PromptException">The setup is for local models, which have no account (<see cref="PromptFailureKind.Unsupported" />), or its account is not a full path (<see cref="PromptFailureKind.Configuration" />); or the tool is missing, or could not sign out.</exception>
    Task SignOut(PromptSetup setup, bool allowMachine = false, CancellationToken cancellation = default);

    /// <summary>
    /// Takes over the folder of an account that was signed in to without <see cref="SignIn" />, such as with the tool itself, so that <see cref="Forget" /> can delete it with everything in it. Only a folder that holds a sign-in is taken, and never one that is or holds the home folder or a folder of the machine's sign-in.
    /// </summary>
    /// <param name="setup">The tool and the account.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>A task that completes once the folder is taken over.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="setup" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">The setup is for the machine's own sign-in, or its folder is or holds the home folder or a folder of that sign-in.</exception>
    /// <exception cref="PromptException">The setup is for local models, which have no account (<see cref="PromptFailureKind.Unsupported" />), or its account is not a full path (<see cref="PromptFailureKind.Configuration" />); or the account is not signed in to (<see cref="PromptFailureKind.Authentication" />), or the tool is missing or did not answer.</exception>
    Task Adopt(PromptSetup setup, CancellationToken cancellation = default);

    /// <summary>
    /// Signs an account out and deletes its folder with the tool's conversations. Afterwards the library's sessions on it can no longer be used, only deleted, so dispose those that are open before. Only a folder that <see cref="SignIn" /> made or <see cref="Adopt" /> took over is deleted, and never the machine's own.
    /// </summary>
    /// <param name="setup">The tool and the account.</param>
    /// <param name="cancellation">Cancels the sign-out.</param>
    /// <returns><see langword="true" /> when the folder was there and is gone, <see langword="false" /> when there was none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="setup" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">The setup is for the machine's own sign-in, or its folder is or holds the home folder or a folder of that sign-in.</exception>
    /// <exception cref="PromptException">The setup is for local models, which have no account (<see cref="PromptFailureKind.Unsupported" />), or its account is not a full path (<see cref="PromptFailureKind.Configuration" />); or the folder was neither made by <see cref="SignIn" /> nor taken over by <see cref="Adopt" />, or the account could not be signed out or deleted.</exception>
    Task<bool> Forget(PromptSetup setup, CancellationToken cancellation = default);

    /// <summary>
    /// Lists the services linked to an account that sessions can be given (<see cref="ClaudeSetup.Connectors" />, <see cref="CodexSetup.Connectors" />), which can take some seconds. GitHub Copilot offers none to an application, so its list is empty.
    /// </summary>
    /// <param name="setup">The tool and the account.</param>
    /// <param name="cancellation">Cancels the listing.</param>
    /// <returns>The connectors.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="setup" /> is <see langword="null" />.</exception>
    /// <exception cref="PromptException">The setup is for local models, which have no account (<see cref="PromptFailureKind.Unsupported" />), or its account is not a full path (<see cref="PromptFailureKind.Configuration" />); or the tool is missing, or did not answer.</exception>
    Task<IReadOnlyList<PromptConnector>> ListConnectors(PromptSetup setup, CancellationToken cancellation = default);
}
