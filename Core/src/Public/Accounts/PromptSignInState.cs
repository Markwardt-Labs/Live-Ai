namespace Markwardt.LiveAi;

/// <summary>
/// How far a sign-in has come (<see cref="IPromptSignIn.State" />).
/// </summary>
public enum PromptSignInState
{
    /// <summary>
    /// It waits for the person to do their part at the address.
    /// </summary>
    Waiting,

    /// <summary>
    /// The code the person brought back is being checked.
    /// </summary>
    Checking,

    /// <summary>
    /// The account is signed in.
    /// </summary>
    Completed,

    /// <summary>
    /// The provider refused it, or the tool stopped.
    /// </summary>
    Failed,

    /// <summary>
    /// The person did not do their part in time.
    /// </summary>
    Expired,

    /// <summary>
    /// The application ended it.
    /// </summary>
    Canceled
}
