namespace Markwardt.LiveAi;

/// <summary>
/// A model that can be picked by name for a session (<see cref="IPromptSessionConfiguration.Model" />), as <see cref="IPrompter.ListModels" /> reports it. A model is not tied to a version: without one a session runs the latest, whichever that is when a prompt starts. Claude Code's models are the names it takes itself (<c>opus</c>, <c>sonnet</c>), Codex's are the families of its models (<c>sol</c> for <c>gpt-5.6-sol</c>), and a local server's are the models it has.
/// </summary>
public sealed record PromptModelChoice
{
    /// <summary>
    /// Gets what <see cref="IPromptSessionConfiguration.Model" /> takes to run this model.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Gets the name to show for the model.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the version a session runs when it names none, which changes as the tool gets newer ones.
    /// </summary>
    public required PromptModelVersion Latest { get; init; }

    /// <summary>
    /// Gets the versions that can be asked for (<see cref="IPromptSessionConfiguration.ModelVersion" />), the newest first and with the latest one among them, or none for a model whose name has no version in it.
    /// </summary>
    public IReadOnlyList<PromptModelVersion> Versions { get; init; } = [];
}
