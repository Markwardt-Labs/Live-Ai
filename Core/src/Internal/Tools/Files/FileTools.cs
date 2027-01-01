namespace Markwardt.LiveAi;

/// <summary>
/// Builds the tools that work on the files of a store.
/// </summary>
internal interface IFileTools
{
    /// <summary>
    /// Gets the names of the tools, in the order they are built.
    /// </summary>
    IReadOnlyList<string> Names { get; }

    /// <summary>
    /// Builds the tools for a store.
    /// </summary>
    /// <param name="store">The files the tools work on, with the storage folders of the session at their names in its top level.</param>
    /// <returns>The tools.</returns>
    IReadOnlyList<PromptTool> Create(IStore store);
}

/// <inheritdoc />
/// <param name="locks">Keeps two changes of one file apart, or <see langword="null" /> for the locks all sessions share.</param>
/// <param name="reader">Reads files up to a limit, or <see langword="null" /> for the default.</param>
/// <param name="operations">Finds, searches and copies, or <see langword="null" /> for the default.</param>
internal sealed class FileTools(IPathLocks? locks = null, IBoundedReader? reader = null, IFileOperations? operations = null) : IFileTools
{
    private readonly IPathLocks changing = locks ?? PathLocks.Shared;

    private readonly IBoundedReader reader = reader ?? new BoundedReader();

    private readonly IFileOperations operations = operations ?? new FileOperations();

    private readonly ITextDiff diff = new TextDiff();

    private readonly int diffLimit = 40000;

    private readonly int readLines = 2000;

    private readonly int lineLength = 2000;

    /// <inheritdoc />
    public IReadOnlyList<string> Names { get; } = ["list_directory", "find_files", "search_files", "read_file", "write_file", "edit_file", "delete_file", "move_file", "copy_file", "diff_files"];

    /// <inheritdoc />
    public IReadOnlyList<PromptTool> Create(IStore store)
        => [
            PromptTool.Library(ToolJson.Default.DirectoryInput, "list_directory", "Lists the files and folders directly in a folder (folders end with /). " + Where() + $" Leave path out to list the workspace, {PromptStorageNames.Session} and {PromptStorageNames.Temp}.", (input, cancellation) => ListDirectory(store, input, cancellation)),
            PromptTool.Library(ToolJson.Default.FindInput, "find_files", "Finds files by glob pattern, as paths you can give the other tools. A pattern without / (like *.cs) matches file names at any depth; with / (like src/**/*.md) it matches the whole path. * matches within a folder name, ** across folders, ? one character.", (input, cancellation) => operations.Find(store, input.Pattern, input.Path, cancellation)),
            PromptTool.Library(ToolJson.Default.SearchInput, "search_files", "Searches file contents with a regular expression and returns path:line:text for each match (at most 200). Optionally limit it to a folder (path) or to files matching a glob (glob). Files that .gitignore leaves out are not searched, unless path is a folder that is itself left out or include_ignored is true." + Where(), (input, cancellation) => operations.Search(store, input.Pattern, input.Path, input.Glob, input.IgnoreCase == true, input.IncludeIgnored == true, cancellation)),
            PromptTool.Library(ToolJson.Default.ReadInput, "read_file", "Reads a text file and returns its lines numbered (line number, tab, text). Reads up to 2000 lines; use offset (first line, starting at 1) and limit to read more or a part.", (input, cancellation) => ReadFile(store, input, cancellation)),
            PromptTool.Library(ToolJson.Default.WriteInput, "write_file", "Creates a file, or replaces the whole content of an existing one, with the given text. Missing folders are created. To change part of a file, use edit_file." + Changes(store), (input, cancellation) => WriteFile(store, input, cancellation)),
            PromptTool.Library(ToolJson.Default.EditInput, "edit_file", "Replaces text in a file. old_string must match the file exactly (including whitespace) and, unless replace_all is true, exactly once: include enough surrounding text to make it unique. replace_all replaces every occurrence, for example to rename something." + Changes(store), (input, cancellation) => EditFile(store, input, cancellation)),
            PromptTool.Library(ToolJson.Default.PathInput, "delete_file", "Deletes a file, or a folder with everything in it." + Changes(store), (input, cancellation) => DeleteFile(store, input, cancellation)),
            PromptTool.Library(ToolJson.Default.MoveInput, "move_file", "Moves or renames a file, or a folder with everything in it. The destination must not exist." + Changes(store) + Where(), (input, cancellation) => MoveFile(store, input, cancellation)),
            PromptTool.Library(ToolJson.Default.MoveInput, "copy_file", "Copies a file, or a folder with everything in it, to a new place. The destination must not exist." + (store.IsReadOnly ? $" It has to be in {PromptStorageNames.Session} or {PromptStorageNames.Temp}, as the workspace can only be read." : string.Empty) + Where(), (input, cancellation) => CopyFile(store, input, cancellation)),
            PromptTool.Library(ToolJson.Default.DiffInput, "diff_files", "Compares two text files line by line and returns the differences as a unified diff (lines starting with - are only in the first file, lines starting with + only in the second), or says that they are identical (also when only the line endings differ, which it tells). Use it to review what changed between two versions, or to check two copies.", (input, cancellation) => DiffFiles(store, input, cancellation))
        ];

    private string Changes(IStore store)
        => store.IsReadOnly ? $" It works only on files in {PromptStorageNames.Session} and {PromptStorageNames.Temp}, as the workspace can only be read." : string.Empty;

    private string Where()
        => $" A path is relative to the workspace, your working directory, except that one starting with {PromptStorageNames.Session} is in storage that is lost when the session ends (for example {PromptStorageNames.Session}/notes.txt), and one starting with {PromptStorageNames.Temp} is in the temporary folder of the session, where what you did not use for a while is removed. An absolute path is a path on this machine, which only works if the workspace allows it.";

    private async Task<string> ListDirectory(IStore store, DirectoryInput input, CancellationToken cancellation = default)
    {
        List<StoreEntry> entries = await store.List((input.Path ?? string.Empty).Cleaned(), false, cancellation).ToListAsync(cancellation);

        return entries.Count == 0 ? "(empty)" : string.Join('\n', entries.OrderByDescending(entry => entry.IsDirectory).ThenBy(entry => entry.Path, StringComparer.Ordinal).Select(entry => entry.IsDirectory ? $"{entry.Path}/" : entry.Path));
    }

    private async Task<string> ReadFile(IStore store, ReadInput input, CancellationToken cancellation = default)
    {
        string path = input.Path.Cleaned();
        string text = await reader.ReadText(store, path, cancellation);

        if (text.Contains('\0'))
        {
            throw new InvalidOperationException($"'{path}' is a binary file.");
        }

        string[] lines = text.Split('\n');

        if (lines.Length > 0 && lines[^1].Length == 0)
        {
            lines = lines[..^1];
        }

        int start = Math.Max(1, input.Offset ?? 1);
        int count = Math.Max(1, input.Limit ?? readLines);
        string[] part = lines.Skip(start - 1).Take(count).ToArray();

        if (part.Length == 0)
        {
            return lines.Length == 0 ? "(empty file)" : $"(the file has {lines.Length} lines; offset {start} is past the end)";
        }

        string numbered = string.Join('\n', part.Select((line, index) => $"{start + index}\t{line.TrimEnd('\r').Shortened(lineLength)}"));
        return start - 1 + part.Length < lines.Length ? $"{numbered}\n(showing lines {start} to {start - 1 + part.Length} of {lines.Length}; use offset to read more)" : numbered;
    }

    private async Task<string> WriteFile(IStore store, WriteInput input, CancellationToken cancellation = default)
    {
        string path = input.Path.Cleaned();

        if (path.Length == 0)
        {
            throw new InvalidOperationException("A file path is required.");
        }

        using IDisposable held = await changing.Hold(store, [path], cancellation);
        await store.WriteText(path, input.Content, cancellation);
        return $"Wrote {path} ({input.Content.Split('\n').Length} lines).";
    }

    private async Task<string> EditFile(IStore store, EditInput input, CancellationToken cancellation = default)
    {
        string path = input.Path.Cleaned();

        if (input.OldString.Length == 0)
        {
            throw new InvalidOperationException("old_string must not be empty; to create or replace a whole file use write_file.");
        }

        if (input.OldString == input.NewString)
        {
            throw new InvalidOperationException("old_string and new_string are the same.");
        }

        using IDisposable held = await changing.Hold(store, [path], cancellation);
        (string text, Encoding encoding) = await ReadExact(store, path, cancellation);
        int count = 0;

        for (int at = text.IndexOf(input.OldString, StringComparison.Ordinal); at >= 0; at = text.IndexOf(input.OldString, at + input.OldString.Length, StringComparison.Ordinal))
        {
            count++;
        }

        if (count == 0)
        {
            throw new InvalidOperationException("old_string was not found in the file. It must match exactly, including whitespace.");
        }

        if (count > 1 && input.ReplaceAll != true)
        {
            throw new InvalidOperationException($"old_string matches {count} times. Include more surrounding text to make it unique, or set replace_all to replace every occurrence.");
        }

        byte[] edited = [.. encoding.GetPreamble(), .. encoding.GetBytes(text.Replace(input.OldString, input.NewString, StringComparison.Ordinal))];
        cancellation.ThrowIfCancellationRequested();

        await using (Stream stream = await store.Open(path, StoreOpenMode.Replace, cancellation))
        {
            await stream.WriteAsync(edited, cancellation);
        }

        return $"Edited {path} ({count} {(count == 1 ? "replacement" : "replacements")}).";
    }

    // For a file that is written back whole, whose bytes must survive being text for a moment.
    private async Task<(string Text, Encoding Encoding)> ReadExact(IStore store, string path, CancellationToken cancellation = default)
    {
        ReadOnlyMemory<byte> content = await reader.ReadBytes(store, path, reader.TextLimit, "file", cancellation);
        Encoding encoding = content.Span switch
        {
            [0xEF, 0xBB, 0xBF, ..] => new UTF8Encoding(true, true),
            [0xFF, 0xFE, ..] => new UnicodeEncoding(false, true, true),
            [0xFE, 0xFF, ..] => new UnicodeEncoding(true, true, true),
            _ => new UTF8Encoding(false, true)
        };

        try
        {
            string text = encoding.GetString(content.Span[encoding.GetPreamble().Length..]);
            return text.Contains('\0') ? throw new InvalidOperationException($"'{path}' is a binary file.") : (text, encoding);
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidOperationException($"'{path}' is not UTF-8 text, and editing it would damage what is not. Replace the whole file with write_file if that is meant, or convert it first.");
        }
    }

    private async Task<string> DeleteFile(IStore store, PathInput input, CancellationToken cancellation = default)
    {
        string path = input.Path.Cleaned();

        if (path.Length == 0)
        {
            throw new InvalidOperationException("The top folder itself cannot be deleted.");
        }

        using IDisposable held = await changing.Hold(store, [path], cancellation);
        await store.Delete(path, cancellation);
        return $"Deleted {path}.";
    }

    private async Task<string> MoveFile(IStore store, MoveInput input, CancellationToken cancellation = default)
    {
        string from = input.From.Cleaned();
        string to = input.To.Cleaned();

        if (from.Length == 0 || to.Length == 0)
        {
            throw new InvalidOperationException("Both paths must name a file or a folder.");
        }

        using IDisposable held = await changing.Hold(store, [from, to], cancellation);
        await store.Move(from, to, cancellation);
        return $"Moved {from} to {to}.";
    }

    private async Task<string> CopyFile(IStore store, MoveInput input, CancellationToken cancellation = default)
    {
        using IDisposable held = await changing.Hold(store, [input.To.Cleaned()], cancellation);
        return await operations.Copy(store, input.From, input.To, cancellation);
    }

    private async Task<string> DiffFiles(IStore store, DiffInput input, CancellationToken cancellation = default)
    {
        string first = (input.PathA ?? string.Empty).Cleaned();
        string second = (input.PathB ?? string.Empty).Cleaned();

        if (first.Length == 0 || second.Length == 0)
        {
            throw new InvalidOperationException("Give the paths of both files.");
        }

        string textA = await DiffText(store, first, cancellation);
        string textB = await DiffText(store, second, cancellation);
        string[] linesA = DiffLines(textA);
        string[] linesB = DiffLines(textB);
        string diff = this.diff.Unified(first, second, linesA, linesB, Math.Clamp(input.ContextLines ?? 3, 0, 20));

        if (diff.Length == 0)
        {
            return textA == textB ? "The files are identical." : "The lines of the files are identical; only their line endings differ.";
        }

        return diff.Length > diffLimit ? diff[..diffLimit] + $"\n[cut after {diffLimit} characters]" : diff;
    }

    private async Task<string> DiffText(IStore store, string path, CancellationToken cancellation = default)
    {
        string text = await reader.ReadText(store, path, cancellation);
        return text.Contains('\0') ? throw new InvalidOperationException($"'{path}' is a binary file.") : text;
    }

    private string[] DiffLines(string text)
    {
        string[] lines = [.. text.Split('\n').Select(line => line.TrimEnd('\r'))];
        return lines.Length > 0 && lines[^1].Length == 0 ? lines[..^1] : lines;
    }

    /// <summary>
    /// The arguments of a tool that takes one path.
    /// </summary>
    /// <param name="Path">The path of the file or folder.</param>
    internal sealed record PathInput(string Path);

    /// <summary>
    /// The arguments of the tool that lists a folder.
    /// </summary>
    /// <param name="Path">The folder, or <see langword="null" /> for the top, the workspace, the session storage and the temporary folder.</param>
    internal sealed record DirectoryInput(string? Path = null);

    /// <summary>
    /// The arguments of the tool that finds files by name.
    /// </summary>
    /// <param name="Pattern">The glob pattern.</param>
    /// <param name="Path">The folder to search, or <see langword="null" /> for everything.</param>
    internal sealed record FindInput(string Pattern, string? Path = null);

    /// <summary>
    /// The arguments of the tool that searches file contents.
    /// </summary>
    /// <param name="Pattern">The regular expression.</param>
    /// <param name="Path">The folder to search, or <see langword="null" /> for everything.</param>
    /// <param name="Glob">A glob pattern the files must match, or <see langword="null" /> for any.</param>
    /// <param name="IgnoreCase">Whether case is ignored.</param>
    /// <param name="IncludeIgnored">Whether files that .gitignore leaves out are searched too.</param>
    internal sealed record SearchInput(string Pattern, string? Path = null, string? Glob = null, [property: JsonPropertyName("ignore_case")] bool? IgnoreCase = null, [property: JsonPropertyName("include_ignored")] bool? IncludeIgnored = null);

    /// <summary>
    /// The arguments of the tool that reads a file.
    /// </summary>
    /// <param name="Path">The path of the file.</param>
    /// <param name="Offset">The first line to return, starting at 1.</param>
    /// <param name="Limit">The number of lines to return.</param>
    internal sealed record ReadInput(string Path, int? Offset = null, int? Limit = null);

    /// <summary>
    /// The arguments of the tool that writes a file.
    /// </summary>
    /// <param name="Path">The path of the file.</param>
    /// <param name="Content">The whole new content.</param>
    internal sealed record WriteInput(string Path, string Content);

    /// <summary>
    /// The arguments of the tool that edits a file.
    /// </summary>
    /// <param name="Path">The path of the file.</param>
    /// <param name="OldString">The text to replace.</param>
    /// <param name="NewString">The text to put in its place.</param>
    /// <param name="ReplaceAll">Whether every occurrence is replaced and not only a unique one.</param>
    internal sealed record EditInput(string Path, [property: JsonPropertyName("old_string")] string OldString, [property: JsonPropertyName("new_string")] string NewString, [property: JsonPropertyName("replace_all")] bool? ReplaceAll = null);

    /// <summary>
    /// The arguments of the tools that move or copy.
    /// </summary>
    /// <param name="From">The path to move or copy.</param>
    /// <param name="To">The path it goes to.</param>
    internal sealed record MoveInput(string From, string To);

    /// <summary>
    /// The arguments of the tool that compares two files.
    /// </summary>
    /// <param name="PathA">The path of the first file.</param>
    /// <param name="PathB">The path of the second file.</param>
    /// <param name="ContextLines">How many unchanged lines to show around a change, or <see langword="null" /> for three.</param>
    internal sealed record DiffInput([property: JsonPropertyName("path_a")] string? PathA = null, [property: JsonPropertyName("path_b")] string? PathB = null, [property: JsonPropertyName("context_lines")] int? ContextLines = null);
}
