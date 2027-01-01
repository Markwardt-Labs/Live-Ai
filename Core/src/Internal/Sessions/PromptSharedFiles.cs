namespace Markwardt.LiveAi;

/// <summary>
/// What a helper uses of the session it works for.
/// </summary>
/// <param name="Session">The session storage.</param>
/// <param name="Temp">The temporary folder.</param>
/// <param name="Grants">The folders that may be read outside the workspace, as they change.</param>
internal sealed record PromptSharedFiles(IStore Session, ISessionTemp Temp, ReadGrants Grants);
