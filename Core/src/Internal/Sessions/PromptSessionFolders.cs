namespace Markwardt.LiveAi;

/// <summary>
/// The folders an application chose for a session in place of those the library makes.
/// </summary>
/// <param name="Temp">The full path of the temporary folder, or <see langword="null" /> for the library's own.</param>
/// <param name="SessionStorage">The full path of the folder the session storage moves to when it outgrows memory, or <see langword="null" /> for the library's own.</param>
internal sealed record PromptSessionFolders(string? Temp, string? SessionStorage);
