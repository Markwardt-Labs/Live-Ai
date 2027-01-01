namespace Markwardt.LiveAi;

/// <summary>
/// Finds the program that a command names, so that it is started by its full path and never looked up by the system, which would try the current folder first.
/// </summary>
internal interface IToolProgram
{
    /// <summary>
    /// Finds the program of a command. A name is looked up on the <c>PATH</c> only. A path is taken as given, one that is relative (with a directory separator) from the current folder.
    /// </summary>
    /// <param name="tool">The name of the tool, used in messages.</param>
    /// <param name="command">The name or the path.</param>
    /// <returns>What to start.</returns>
    /// <exception cref="PromptException">There is no such program, or it is a batch file that cannot be started safely.</exception>
    ToolCommand Find(string tool, string command);

    /// <summary>
    /// Finds the file of a command, as <see cref="Find" /> does, without looking at whether it can be started safely.
    /// </summary>
    /// <param name="command">The name or the path.</param>
    /// <returns>The full path, or <see langword="null" /> when there is none.</returns>
    string? Locate(string command);
}

/// <inheritdoc />
/// <param name="isWindows">Whether to look as on Windows, or <see langword="null" /> for the system this runs on.</param>
/// <param name="path">The folders to look in, or <see langword="null" /> for the <c>PATH</c>.</param>
/// <param name="extensions">The extensions of programs on Windows, or <see langword="null" /> for <c>PATHEXT</c>.</param>
internal sealed class ToolProgram(bool? isWindows = null, string? path = null, string? extensions = null) : IToolProgram
{
    private readonly bool windows = isWindows ?? OperatingSystem.IsWindows();

    // The last line of the file npm makes for a command: an interpreter or nothing, its options, the script or program beside the file, and the arguments.
    private readonly Regex shim = new("""(?<interpreter>"%_prog%"|"%~dp0\\node\.exe"|\bnode)?[ \t]*(?<options>(?:--?[^\s"]+[ \t]+)*)"%(?:~dp0|dp0%)\\?(?<target>[^"%]+)"[ \t]+%\*""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <inheritdoc />
    public ToolCommand Find(string tool, string command)
    {
        if (Locate(command) is not { } found)
        {
            throw new PromptException(PromptFailureKind.ToolMissing, $"{tool} could not be started ('{command}'): {(IsName(command) ? "there is no such program on the PATH" : "there is no program at that path")}.");
        }

        return windows && Path.GetExtension(found).ToUpperInvariant() is ".CMD" or ".BAT" ? Behind(found) ?? throw new PromptException(PromptFailureKind.ToolMissing, $"{tool} could not be started ('{command}'): '{found}' is a batch file, which would read the arguments again, and not one npm made. Give the path of the program it starts instead.") : new ToolCommand { Path = found };
    }

    /// <inheritdoc />
    public string? Locate(string command)
        => IsName(command) ? Folders().SelectMany(folder => Candidates(Path.Combine(folder, command))).FirstOrDefault(IsProgram) : command.Length == 0 ? null : Candidates(Path.GetFullPath(command)).FirstOrDefault(IsProgram);

    private bool IsName(string command)
        => command.Length > 0 && !Path.IsPathRooted(command) && !command.Contains('/') && !(windows && command.Contains('\\'));

    // An entry that is relative, or empty, stands for the current folder.
    private IEnumerable<string> Folders()
        => (path ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(windows ? ';' : ':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(folder => windows ? folder.Trim('"') : folder).Where(Path.IsPathFullyQualified);

    // Windows only starts what has one of the extensions; npm puts a script for other shells beside its batch file, without one.
    private IEnumerable<string> Candidates(string file)
    {
        if (!windows)
        {
            return [file];
        }

        string[] known = (extensions ?? Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return known.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase) ? [file] : known.Select(extension => file + extension.ToLowerInvariant());
    }

    private bool IsProgram(string file)
        => File.Exists(file) && (OperatingSystem.IsWindows() || windows || (File.GetUnixFileMode(file) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0);

    private ToolCommand? Behind(string batch)
    {
        string folder = Path.GetDirectoryName(batch)!;
        string text = File.ReadAllText(batch);

        if (shim.Matches(text).LastOrDefault() is not { } line || Path.GetFullPath(Path.Combine(folder, line.Groups["target"].Value.Replace('\\', Path.DirectorySeparatorChar))) is not { } target || !File.Exists(target))
        {
            return null;
        }

        if (!line.Groups["interpreter"].Success)
        {
            return Path.GetExtension(target).Equals(".exe", StringComparison.OrdinalIgnoreCase) ? new ToolCommand { Path = target } : null;
        }

        if (line.Groups["interpreter"].Value.Contains("_prog", StringComparison.Ordinal) && !text.Contains("_prog=node\"", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string beside = Path.Combine(folder, "node.exe");
        return new ToolCommand
        {
            Path = File.Exists(beside) ? beside : Find("Node.js", "node").Path,
            Arguments = [.. line.Groups["options"].Value.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries), target]
        };
    }
}
