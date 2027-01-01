namespace Markwardt.LiveAi;

/// <summary>
/// The files of a session as its tools are given them. It is the same object until the workspace, or how far it reaches, changes.
/// </summary>
/// <param name="Folder">The full path of the workspace.</param>
/// <param name="Files">The workspace, with the session storage and the temporary folder at their places in the top level.</param>
internal sealed record PromptFileView(string Folder, IStore Files);
