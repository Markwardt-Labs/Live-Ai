namespace Markwardt.LiveAi;

/// <summary>
/// A kind of helper the AI of a session can hand a task to by name (<see cref="IPromptSessionConfiguration.Helpers" />), with a provider, model and effort of its own. The AI is shown only the name and the description. A helper of another provider than the session's sends the task, and whatever it reads of the project, to that provider's company.
/// </summary>
public sealed record PromptHelper
{
    /// <summary>
    /// Gets the name the AI chooses the helper by: 1 to 64 letters, digits, underscores and hyphens, unique in the list without regard to case.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets what the helper is for, which the AI reads to choose.
    /// </summary>
    public required string Description { get; init; }

    /// <summary>
    /// Gets the provider the helper runs on and how it signs in. Its workspace path is ignored, since a helper works in the session's workspace, and a missing API key is filled from the environment when the helper runs.
    /// </summary>
    public required PromptSetup Setup { get; init; }

    /// <summary>
    /// Gets which model the helper runs, <see cref="PromptCapability.Balanced" /> by default. It may be stronger than the session's own.
    /// </summary>
    public PromptModelTarget Model { get; init; } = PromptCapability.Balanced;

    /// <summary>
    /// Gets how much effort the helper puts into its task, <see cref="PromptEffort.High" /> by default.
    /// </summary>
    public PromptEffortTarget Effort { get; init; } = PromptEffort.High;
}
