namespace Markwardt.LiveAi;

/// <summary>
/// The program <c>Markwardt.LiveAi.Files</c>, which works on the files of a workspace where the commands of the AI run.
/// </summary>
internal interface IFileProgram
{
    /// <summary>
    /// Finds files by name, as <see cref="IFileScanner.Find" /> does.
    /// </summary>
    /// <param name="pattern">The glob pattern.</param>
    /// <param name="directory">The folder to look in.</param>
    /// <param name="without">Paths that are left out with everything in them.</param>
    /// <param name="cancellation">Cancels the work and ends the program.</param>
    /// <returns>The paths, which are only to be shown and not to be opened.</returns>
    /// <exception cref="IOException">The program does not work, among other reasons.</exception>
    Task<IReadOnlyList<string>> Find(string pattern, string directory, IReadOnlyList<string> without, CancellationToken cancellation = default);

    /// <summary>
    /// Searches the lines of files, as <see cref="IFileScanner.Search" /> does.
    /// </summary>
    /// <param name="pattern">The regular expression.</param>
    /// <param name="directory">The folder to search.</param>
    /// <param name="glob">A glob pattern the files must match, or <see langword="null" /> for any.</param>
    /// <param name="ignoreCase">Whether case is ignored.</param>
    /// <param name="without">Paths that are left out with everything in them.</param>
    /// <param name="includesIgnored">Whether ignored files are searched too.</param>
    /// <param name="cancellation">Cancels the work and ends the program.</param>
    /// <returns>The lines, whose paths are only to be shown and not to be opened.</returns>
    /// <exception cref="IOException">The program does not work, among other reasons.</exception>
    Task<IReadOnlyList<FileMatch>> Search(string pattern, string directory, string? glob, bool ignoreCase, IReadOnlyList<string> without, bool includesIgnored = false, CancellationToken cancellation = default);

    /// <summary>
    /// Lists everything below a folder.
    /// </summary>
    /// <param name="directory">The folder.</param>
    /// <param name="cancellation">Cancels the work and ends the program.</param>
    /// <returns>The entries, whose paths stay below the folder.</returns>
    /// <exception cref="IOException">The program does not work, among other reasons.</exception>
    Task<IReadOnlyList<StoreEntry>> List(string directory, CancellationToken cancellation = default);

    /// <summary>
    /// Copies a file, or a folder with everything in it.
    /// </summary>
    /// <param name="from">The file or folder.</param>
    /// <param name="to">Where the copy goes; nothing may be there.</param>
    /// <param name="cancellation">Cancels the work and ends the program, which removes what it made if it can.</param>
    /// <returns>A task that completes once everything is copied.</returns>
    /// <exception cref="IOException">The program does not work, among other reasons.</exception>
    Task Copy(string from, string to, CancellationToken cancellation = default);

    /// <summary>
    /// Deletes a file, or a folder with everything in it. A link is deleted without what it leads to.
    /// </summary>
    /// <param name="path">The file or folder.</param>
    /// <param name="cancellation">Cancels the work and ends the program, which leaves what it had not reached.</param>
    /// <returns>A task that completes once it is gone.</returns>
    /// <exception cref="IOException">The program does not work, among other reasons.</exception>
    Task Delete(string path, CancellationToken cancellation = default);

    /// <summary>
    /// Removes entries of the temporary folder with everything in them, also what is marked read-only. A link is removed without what it leads to.
    /// </summary>
    /// <param name="names">The names of the entries.</param>
    /// <param name="cancellation">Cancels the work and ends the program.</param>
    /// <returns>A task that completes once they are gone.</returns>
    /// <exception cref="IOException">The program does not work, or an entry could not be removed.</exception>
    Task Clear(IReadOnlyList<string> names, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="workspace">The workspace as it is seen here.</param>
/// <param name="command">The command line of the program.</param>
/// <param name="starter">Gives what starts it, or <see langword="null" /> to start it here.</param>
/// <param name="variables">What the application sets or removes for it, or <see langword="null" /> for nothing.</param>
/// <param name="temp">Gives the temporary folder as it is seen here when the program is to work in it too, or <see langword="null" /> when it is not. The program finds it in <c>LIVEAI_TEMP</c>, as commands do.</param>
internal sealed class FileProgram(DiskStore workspace, string command, Func<IToolProcessStarter?>? starter = null, IReadOnlyDictionary<string, string?>? variables = null, Func<string?>? temp = null) : IFileProgram
{
    private readonly ShellProcess shell = new(starter, variables);

    private readonly int greetingLimit = 4096;

    private readonly TimeSpan errorGrace = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Gets how long the program may take to start and greet.
    /// </summary>
    public TimeSpan StartLimit { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Gets how long the program may look through files.
    /// </summary>
    public TimeSpan LookLimit { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Gets how long the program may copy or delete.
    /// </summary>
    public TimeSpan CopyLimit { get; init; } = TimeSpan.FromHours(1);

    /// <summary>
    /// Gets how long the program has to end by itself after its input was closed.
    /// </summary>
    public TimeSpan LookGrace { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Gets how long a program that copies has to end by itself after its input was closed, in which it removes what it made.
    /// </summary>
    public TimeSpan CopyGrace { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets the most bytes of an answer that are read.
    /// </summary>
    public int AnswerLimit { get; init; } = 64 * 1024 * 1024;

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> Find(string pattern, string directory, IReadOnlyList<string> without, CancellationToken cancellation = default)
        => Whole((await Run(Request(FileRequestKind.Find, directory) with { Pattern = pattern, Without = without }, cancellation)).Paths, path => path is not null);

    /// <inheritdoc />
    public async Task<IReadOnlyList<FileMatch>> Search(string pattern, string directory, string? glob, bool ignoreCase, IReadOnlyList<string> without, bool includesIgnored = false, CancellationToken cancellation = default)
        => Whole((await Run(Request(FileRequestKind.Search, directory) with { Pattern = pattern, Glob = glob, IgnoreCase = ignoreCase, IncludesIgnored = includesIgnored, Without = without }, cancellation)).Matches, match => match is { Path: not null, Text: not null });

    /// <inheritdoc />
    public async Task<IReadOnlyList<StoreEntry>> List(string directory, CancellationToken cancellation = default)
        => Whole((await Run(Request(FileRequestKind.List, directory), cancellation)).Entries, entry => entry?.Path is { Length: > 0 } path && IsBelow(path));

    /// <inheritdoc />
    public async Task Copy(string from, string to, CancellationToken cancellation = default)
        => await Run(Request(FileRequestKind.Copy, from, to), cancellation);

    /// <inheritdoc />
    public async Task Delete(string path, CancellationToken cancellation = default)
        => await Run(Request(FileRequestKind.Delete, path), cancellation);

    /// <inheritdoc />
    public async Task Clear(IReadOnlyList<string> names, CancellationToken cancellation = default)
        => await Run(Request(FileRequestKind.Clear, PromptStorageNames.Temp) with { Names = names }, cancellation);

    private FileRequest Request(FileRequestKind kind, string path, string? to = null)
    {
        bool isTemp = temp is not null && (IsTemp(path) || to is not null && IsTemp(to));

        // Without its folder the path would be taken for one in the workspace.
        if (isTemp && temp?.Invoke() is null)
        {
            throw new IOException("The temporary folder of the session is not there any more.");
        }

        return new() { Kind = kind, Folders = [.. workspace.Names.Select(name => name.Replace(Path.DirectorySeparatorChar, '/'))], IsSandboxed = workspace.IsSandboxed, Path = path, To = to, Temp = isTemp ? PromptStorageNames.Temp : null };
    }

    // The workspace has no such path of its own, since the temporary folder hides what is there under its name.
    private bool IsTemp(string path)
        => path == PromptStorageNames.Temp || path.StartsWith(PromptStorageNames.Temp + "/", StringComparison.Ordinal);

    // An application may join such a path to a folder of its own.
    private bool IsBelow(string path)
        => !Path.IsPathRooted(path) && path.Resolved() == path && !path.Contains('\0') && (Path.DirectorySeparatorChar == '/' || !path.Contains(Path.DirectorySeparatorChar));

    private IReadOnlyList<T> Whole<T>(IReadOnlyList<T>? items, Func<T, bool> isValid)
        => items is not null && items.All(isValid) ? items : throw Failed("It gave an answer that makes no sense.");

    private async Task<FileAnswer> Run(FileRequest request, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        bool isLong = request.Kind is FileRequestKind.Copy or FileRequestKind.Delete or FileRequestKind.Clear;
        using IShellCommand running = Start(out FileChannel channel);
        ShellOutput errors = new();
        Task reading = shell.ReadErrors(running.Process, errors);
        FileAnswer answer;

        try
        {
            FileGreeting greeting = await Within(token => channel.Receive(FileJson.Default.FileGreeting, greetingLimit, token), StartLimit, cancellation);
            Check(greeting);
            answer = await Within(token => Exchange(channel, request, token), isLong ? CopyLimit : LookLimit, cancellation);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException or TimeoutException or NotSupportedException)
        {
            await Task.WhenAny(reading, Task.Delay(errorGrace, CancellationToken.None));
            string reason = exception switch
            {
                EndOfStreamException => "It ended without an answer.",
                InvalidDataException => "It answered more than can be taken.",
                JsonException => "It did not answer as that program does.",
                _ => exception.Message
            };
            throw Failed(reason, errors.Tail(20).Shortened(2000).Trim(), exception);
        }
        finally
        {
            await End(running, isLong ? CopyGrace : LookGrace);
        }

        return answer.Failure is { } failure ? throw failure.ToException() : answer;
    }

    private void Check(FileGreeting greeting)
    {
        if (greeting.Name != FileGreeting.Current.Name)
        {
            throw new JsonException();
        }

        if (greeting.Protocol != FileGreeting.Current.Protocol)
        {
            throw new NotSupportedException($"It does not fit this version of Markwardt.LiveAi: it speaks version {greeting.Protocol} of their protocol, and the library version {FileGreeting.Current.Protocol}. Both packages have to be of the same version.");
        }
    }

    private async Task<FileAnswer> Exchange(FileChannel channel, FileRequest request, CancellationToken cancellation = default)
    {
        try
        {
            await channel.Send(request, FileJson.Default.FileRequest, cancellation);
        }
        catch (IOException)
        {
            // It ended already, and what it wrote before that tells more.
        }

        return await channel.Receive(FileJson.Default.FileAnswer, AnswerLimit, cancellation);
    }

    private async Task<T> Within<T>(Func<CancellationToken, Task<T>> work, TimeSpan limit, CancellationToken cancellation = default)
    {
        using CancellationTokenSource ending = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        ending.CancelAfter(limit);

        try
        {
            // A read or a write of a pipe does not always end when it is cancelled, but it does when the program is.
            return await work(ending.Token).WaitAsync(ending.Token);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new TimeoutException(string.Create(CultureInfo.InvariantCulture, $"It did not answer within {limit.TotalSeconds:0.#} seconds."));
        }
    }

    private IShellCommand Start(out FileChannel channel)
    {
        IShellCommand? running = null;

        try
        {
            running = shell.Start(workspace.Folder, command, workspace.Folder, temp?.Invoke(), true);
            channel = new FileChannel(running.Process.StandardOutput.BaseStream, running.Process.StandardInput.BaseStream);
            _ = running.Process.StandardError;
            return running;
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or IOException)
        {
            running?.Stop();
            running?.Dispose();
            throw Failed($"It could not be started: {exception.Message}", null, exception);
        }
    }

    // Closing its input tells the program to stop, also where only what connects to it runs here.
    private async Task End(IShellCommand running, TimeSpan grace)
    {
        try
        {
            running.Process.StandardInput.Close();
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
        }

        using CancellationTokenSource waiting = new(grace);

        try
        {
            await running.Process.WaitForExitAsync(waiting.Token);
        }
        catch (OperationCanceledException)
        {
            running.Stop();
        }
    }

    private IOException Failed(string reason, string? errors = null, Exception? exception = null)
        => new($"{FileGreeting.Current.Name}, the program that works on the files where the commands run, failed. {reason}{(string.IsNullOrEmpty(errors) ? string.Empty : $" It wrote: {errors}")}", exception);
}
