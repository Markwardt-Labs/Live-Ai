namespace Markwardt.LiveAi;

/// <summary>
/// A sign-in that is under way (<see cref="IPromptAccounts.SignIn" />). The person opens <see cref="Address" /> in any browser, on any device, and either enters <see cref="Code" /> there or brings back a code that goes to <see cref="Enter" />. Disposing it cancels it unless it has ended.
/// </summary>
public interface IPromptSignIn : IAsyncDisposable
{
    /// <summary>
    /// Gets the address the person opens.
    /// </summary>
    Uri Address { get; }

    /// <summary>
    /// Gets the code the person enters at the address, or <see langword="null" /> when there is none to enter.
    /// </summary>
    string? Code { get; }

    /// <summary>
    /// Gets a value indicating whether the person gets a code at the address that has to be given to <see cref="Enter" />. Without it the sign-in completes by itself once they are done.
    /// </summary>
    bool NeedsCode { get; }

    /// <summary>
    /// Gets when the sign-in ends if the person has not done their part.
    /// </summary>
    DateTimeOffset ExpiresAt { get; }

    /// <summary>
    /// Gets how far it has come.
    /// </summary>
    PromptSignInState State { get; }

    /// <summary>
    /// Gets the account once it is signed in. It fails with a <see cref="PromptException" /> of the kind <see cref="PromptFailureKind.Authentication" /> when the sign-in is refused (code <c>sign_in_failed</c>) or expires (code <c>sign_in_expired</c>), and is canceled with the sign-in.
    /// </summary>
    Task<PromptAccount> Completion { get; }

    /// <summary>
    /// Takes the code the person got at the address. Whether it was right shows in <see cref="Completion" />; after a wrong one a new sign-in has to be started.
    /// </summary>
    /// <param name="code">The code.</param>
    /// <param name="cancellation">Cancels handing it over.</param>
    /// <returns>A task that completes once the tool has the code.</returns>
    /// <exception cref="ArgumentException">The code is blank.</exception>
    /// <exception cref="PromptException">The sign-in takes no code (<see cref="NeedsCode" />), has one already or has ended (<see cref="PromptFailureKind.WrongState" />).</exception>
    Task Enter(string code, CancellationToken cancellation = default);

    /// <summary>
    /// Ends the sign-in. The account stays as it was, unless the sign-in had completed.
    /// </summary>
    /// <returns>A task that completes once the tool has ended.</returns>
    Task Cancel();
}
