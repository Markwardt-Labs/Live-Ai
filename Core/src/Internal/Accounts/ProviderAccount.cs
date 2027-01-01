namespace Markwardt.LiveAi;

/// <summary>
/// Works with the sign-in of one account folder through the provider's own tool.
/// </summary>
internal interface IProviderAccount
{
    /// <summary>
    /// Reads who the account is.
    /// </summary>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The account, or <see langword="null" /> when it is not signed in.</returns>
    /// <exception cref="PromptException">The tool is missing or did not answer.</exception>
    Task<PromptAccount?> Read(CancellationToken cancellation = default);

    /// <summary>
    /// Starts a sign-in in the folder, which is there.
    /// </summary>
    /// <param name="cancellation">Cancels the start.</param>
    /// <returns>What the person has to do, and how it goes on.</returns>
    /// <exception cref="PromptException">The tool is missing or could not start a sign-in.</exception>
    Task<ISignInFlow> SignIn(CancellationToken cancellation = default);

    /// <summary>
    /// Signs the account out.
    /// </summary>
    /// <param name="cancellation">Cancels the sign-out.</param>
    /// <returns>A task that completes once it is.</returns>
    /// <exception cref="PromptException">The tool is missing or could not sign out.</exception>
    Task SignOut(CancellationToken cancellation = default);

    /// <summary>
    /// Lists the services linked to the account that sessions can be given.
    /// </summary>
    /// <param name="cancellation">Cancels the listing.</param>
    /// <returns>The connectors, or none for a provider whose tool offers none.</returns>
    /// <exception cref="PromptException">The tool is missing or did not answer.</exception>
    Task<IReadOnlyList<PromptConnector>> ListConnectors(CancellationToken cancellation = default)
        => Task.FromResult<IReadOnlyList<PromptConnector>>([]);
}
