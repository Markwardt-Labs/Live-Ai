namespace Markwardt.LiveAi;

/// <summary>
/// Finds the program of a tool on this machine.
/// </summary>
internal interface IToolFinder
{
    /// <summary>
    /// Finds the program by the command of the environment, or else where installers put it.
    /// </summary>
    /// <param name="provider">Whose tool.</param>
    /// <param name="command">The command of the environment.</param>
    /// <returns>The full path, or <see langword="null" />.</returns>
    string? Find(PromptProvider provider, string command);

    /// <summary>
    /// Finds the program where installers put it, which is where a tool that was just installed is, whatever the environment says.
    /// </summary>
    /// <param name="provider">Whose tool.</param>
    /// <returns>The full path, or <see langword="null" />.</returns>
    string? FindInstalled(PromptProvider provider);
}

/// <inheritdoc />
/// <param name="home">The user's home folder, or <see langword="null" /> for the real one.</param>
/// <param name="variables">Gets a variable of the environment, or <see langword="null" /> for the real ones.</param>
/// <param name="isWindows">Whether to look as on Windows, or <see langword="null" /> for the system this runs on.</param>
internal sealed class ToolFinder(string? home = null, Func<string, string?>? variables = null, bool? isWindows = null) : IToolFinder
{
    private readonly IToolProgram programs = new ToolProgram(isWindows);

    private readonly string user = home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private readonly bool windows = isWindows ?? OperatingSystem.IsWindows();

    /// <inheritdoc />
    public string? Find(PromptProvider provider, string command)
        => programs.Locate(command) ?? FindInstalled(provider);

    /// <inheritdoc />
    public string? FindInstalled(PromptProvider provider)
    {
        string name = provider switch { PromptProvider.Claude => "claude", PromptProvider.Codex => "codex", PromptProvider.Copilot => "copilot", _ => "opencode" };
        return Places(provider).Select(folder => programs.Locate(Path.Combine(folder, name))).FirstOrDefault(found => found is not null) ?? programs.Locate(name);
    }

    private IEnumerable<string> Places(PromptProvider provider)
    {
        string?[] own = provider switch
        {
            PromptProvider.Claude => [Path.Combine(user, ".claude", "local")],
            PromptProvider.Codex => [Variable("CODEX_INSTALL_DIR"), windows ? Below("LOCALAPPDATA", "Programs", "OpenAI", "Codex", "bin") : null],
            PromptProvider.Local => [Path.Combine(user, ".opencode", "bin")],
            _ => []
        };

        string?[] shared = windows
            ? [Path.Combine(user, ".local", "bin"), Below("LOCALAPPDATA", "Microsoft", "WinGet", "Links"), Below("APPDATA", "npm")]
            : [Path.Combine(user, ".local", "bin"), "/usr/local/bin", "/opt/homebrew/bin", "/home/linuxbrew/.linuxbrew/bin", Path.Combine(user, ".npm-global", "bin")];

        return own.Concat(shared).OfType<string>().Where(Path.IsPathFullyQualified);
    }

    private string? Variable(string name)
        => (variables ?? Environment.GetEnvironmentVariable)(name) is { Length: > 0 } value ? value : null;

    private string? Below(string variable, params IReadOnlyList<string> folders)
        => Variable(variable) is { } root ? Path.Combine([root, .. folders]) : null;
}
