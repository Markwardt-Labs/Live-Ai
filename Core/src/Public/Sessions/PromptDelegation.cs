namespace Markwardt.LiveAi;

/// <summary>
/// What the AI of a session may hand to helpers with its <c>delegate</c> tool (<see cref="IPromptSessionConfiguration.Delegation" />).
/// </summary>
public enum PromptDelegation
{
    /// <summary>
    /// A helper can be one of the choices in <see cref="IPromptSessionConfiguration.Helpers" />, or, when no choice is named, one of the session's own provider and model.
    /// </summary>
    Open,

    /// <summary>
    /// A helper has to be one of the choices in <see cref="IPromptSessionConfiguration.Helpers" />. With an empty list there is no <c>delegate</c> tool.
    /// </summary>
    ChoicesOnly,

    /// <summary>
    /// There is no <c>delegate</c> tool.
    /// </summary>
    Off
}
