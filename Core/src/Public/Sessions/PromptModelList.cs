namespace Markwardt.LiveAi;

/// <summary>
/// The models <see cref="IPrompter.ListModels(PromptSetup, CancellationToken)" /> found.
/// </summary>
public sealed record PromptModelList
{
    /// <summary>
    /// Gets the models, the strongest first where their names say which that is.
    /// </summary>
    public required IReadOnlyList<PromptModelChoice> Models { get; init; }

    /// <summary>
    /// Gets a value indicating whether the tool listed them for the account or key. Otherwise it could not be asked, and they are the ones the library knows, which the account may not have.
    /// </summary>
    public required bool IsFromTool { get; init; }
}
