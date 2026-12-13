namespace Markwardt.LiveAi;

/// <summary>
/// Gives Claude Code the instruction files of a project without the rest of its configuration. Leaving the project's settings out also leaves out its CLAUDE.md, so a folder of the library's own, which the AI cannot write, is added with a CLAUDE.md that only imports the project's. Claude Code reads the imports as it does the project's own: a file outside the project stays unread.
/// </summary>
internal interface IClaudeMemory
{
    /// <summary>
    /// Writes the folder that imports the instruction files of a project.
    /// </summary>
    /// <param name="workspace">The folder of the project.</param>
    /// <returns>The folder to add to Claude Code.</returns>
    string Prepare(string workspace);
}

/// <summary>
/// The default <see cref="IClaudeMemory" />.
/// </summary>
/// <param name="folder">Where the folders are kept, or <see langword="null" /> for a folder of the user's own application data.</param>
internal sealed class ClaudeMemory(string? folder = null) : IClaudeMemory
{
    private readonly string root = Path.Combine(folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Markwardt.LiveAi"), "memory");

    private readonly Lock writing = new();

    /// <inheritdoc />
    public string Prepare(string workspace)
    {
        string project = Path.GetFullPath(workspace);
        string made = Path.Combine(root, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(project)))[..16]);
        string rules = Path.Combine(project, ".claude", "rules");
        IEnumerable<string> found = Directory.Exists(rules) ? Directory.EnumerateFiles(rules, "*.md", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }).Order(StringComparer.Ordinal) : [];
        IEnumerable<string> files = [Path.Combine(project, "CLAUDE.md"), Path.Combine(project, ".claude", "CLAUDE.md"), Path.Combine(project, "CLAUDE.local.md"), .. found];
        string imports = string.Concat(files.Select(file => $"@{file.Replace('\\', '/').Replace(" ", "\\ ")}\n"));

        lock (writing)
        {
            Directory.CreateDirectory(made);
            string memory = Path.Combine(made, "CLAUDE.md");
            string pending = $"{memory}.{Guid.NewGuid():N}";
            File.WriteAllText(pending, imports);
            File.Move(pending, memory, true);
        }

        return made;
    }
}
