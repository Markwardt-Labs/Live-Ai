namespace Markwardt.LiveAi;

/// <summary>
/// The part of what is below a path of a store that is elsewhere.
/// </summary>
/// <param name="Program">Works on the files there.</param>
/// <param name="Path">The path as the program is given it.</param>
/// <param name="Here">The paths in the store of the folders below that are here instead, and hide what is there under their names.</param>
internal sealed record ElsewherePart(IFileProgram Program, string Path, IReadOnlyList<string> Here);
