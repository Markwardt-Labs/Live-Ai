namespace Markwardt.LiveAi;

/// <summary>
/// The files of a folder on disk. A relative path is relative to the folder and an absolute path is a path on this machine. In a sandbox only what lies inside the folder is reachable: a path that leads outside, also through a link, is refused. A sandbox also refuses changes inside a <c>.git</c> folder, since git runs the programs its settings name. Without one every path on the machine is.
/// </summary>
/// <param name="root">The full path of the folder.</param>
/// <param name="sandbox">Whether only paths inside the folder are accepted.</param>
/// <param name="aliases">Full paths the folder has elsewhere, with <c>/</c> between the names, so that a path that starts with one is a path in the folder, or <see langword="null" /> for none.</param>
/// <param name="writesInPlace">Whether a file whose folder takes no new one is written itself, which also changes it under any other name it has.</param>
internal sealed class DiskStore(string root, bool sandbox = true, IReadOnlyList<string>? aliases = null, bool writesInPlace = true) : IStore, IStoreTransfer, IDiskBacked, IPathIdentity
{
    /// <summary>
    /// Makes a store of an existing folder.
    /// </summary>
    /// <param name="path">The folder, relative to the current directory or absolute.</param>
    /// <param name="sandbox">Whether only paths inside the folder are accepted.</param>
    /// <returns>The store.</returns>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist.</exception>
    public static DiskStore Open(string path, bool sandbox = true)
        => Directory.Exists(Path.GetFullPath(path)) ? new DiskStore(Path.GetFullPath(path), sandbox) : throw new DirectoryNotFoundException($"The folder '{path}' does not exist.");

    private readonly string besidePrefix = ".liveai-";

    private readonly string besideSuffix = ".tmp";

    private readonly TimeSpan besideLifetime = TimeSpan.FromDays(1);

    private string? canonicalRoot;

    /// <summary>
    /// Gets the full path of the folder.
    /// </summary>
    public string Folder => root;

    /// <summary>
    /// Gets a value indicating whether only paths inside the folder are accepted.
    /// </summary>
    public bool IsSandboxed => sandbox;

    /// <summary>
    /// Gets the full paths of the folder: the one it was given, and the one that leads to when it goes through a link.
    /// </summary>
    internal IReadOnlyList<string> Names => [.. new[] { Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), Root }.Distinct(StringComparer.Ordinal)];

    private string Root => canonicalRoot ??= Canonical(Path.GetFullPath(root));

    /// <inheritdoc />
    public IAsyncEnumerable<StoreEntry> List(string directory, bool recursive = false, CancellationToken cancellation = default)
    {
        string path = Resolve(directory);

        if (!Directory.Exists(path))
        {
            throw new DirectoryNotFoundException($"The folder '{directory}' does not exist.");
        }

        return Enumerate(path, string.Empty, recursive, [path], cancellation).ToAsyncEnumerable();
    }

    /// <inheritdoc />
    public Task<bool> IsFolder(string path, CancellationToken cancellation = default)
        => Task.FromResult(Directory.Exists(Resolve(path)));

    /// <inheritdoc />
    public Task<long> GetSize(string path, CancellationToken cancellation = default)
    {
        string full = Resolve(path);

        if (File.Exists(full))
        {
            return Task.FromResult(new FileInfo(full).Length);
        }

        if (!Directory.Exists(full))
        {
            throw new FileNotFoundException($"'{path}' does not exist.");
        }

        return Task.FromResult(Enumerate(full, string.Empty, true, [full], cancellation).Where(entry => !entry.IsDirectory).Sum(entry => new FileInfo(Path.Combine(full, entry.Path)).Length));
    }

    /// <inheritdoc />
    public Task Copy(string from, string to, CancellationToken cancellation = default)
        => Duplicate(from, this, to, cancellation);

    /// <inheritdoc />
    public async Task<bool> TryCopyTo(string from, IStore target, string to, CancellationToken cancellation = default)
    {
        if (target is not IDiskBacked backed || backed.Writable(to) is not { } other)
        {
            return false;
        }

        await Duplicate(from, other, to, cancellation);
        return true;
    }

    /// <inheritdoc />
    public DiskStore? Writable(string path)
        => this;

    /// <inheritdoc />
    public (object? Holder, string Path) Identify(string path)
        => (null, Canonical(Full(path)));

    private async Task Duplicate(string from, DiskStore other, string to, CancellationToken cancellation)
    {
        string source = Resolve(from);
        string destination = other.Resolve(to);
        other.Changeable(to, destination);

        if (source == Root || destination == other.Root || Path.GetPathRoot(destination) == destination)
        {
            throw new ArgumentException("The root of the store itself cannot be copied or be the destination.");
        }

        bool file = File.Exists(source);

        if (!file && !Directory.Exists(source))
        {
            throw new FileNotFoundException($"'{from}' does not exist.");
        }

        if (File.Exists(destination) || Directory.Exists(destination))
        {
            throw new IOException($"'{to}' already exists.");
        }

        if (!file && destination.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new IOException($"The folder '{from}' cannot be copied into itself.");
        }

        other.EnsureFolder(Path.GetDirectoryName(destination)!);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

        if (file)
        {
            await CopyFile(from, source, other, to, destination, cancellation);
            return;
        }

        // Made under a name of its own, so that what is removed after a failure is never something that was there.
        string beside = other.Beside(destination);

        try
        {
            await CopyTree(source, other, beside, [source], cancellation);
            Directory.Move(beside, destination);
        }
        catch
        {
            other.Discard(beside);
            throw;
        }
    }

    /// <inheritdoc />
    public Task<Stream> Open(string path, StoreOpenMode mode, CancellationToken cancellation = default)
    {
        string full = Resolve(path);
        bool existing = mode is StoreOpenMode.Read or StoreOpenMode.Open;

        if (existing && !File.Exists(full))
        {
            throw new FileNotFoundException($"The file '{path}' does not exist.");
        }

        if (mode != StoreOpenMode.Read)
        {
            Changeable(path, full);
        }

        if (!existing)
        {
            if (Directory.Exists(full))
            {
                throw new IOException($"'{path}' is a folder.");
            }

            if (mode == StoreOpenMode.Create && File.Exists(full))
            {
                throw new IOException($"'{path}' already exists.");
            }

            EnsureFolder(Path.GetDirectoryName(full)!);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        }

        if (mode != StoreOpenMode.Create)
        {
            Regular(path, full);
        }

        return Task.FromResult<Stream>(mode switch
        {
            StoreOpenMode.Read => OpenRead(path, full),
            StoreOpenMode.Open => OpenFile(path, full, FileMode.Open, FileAccess.ReadWrite, FileShare.None),
            StoreOpenMode.Create => OpenFile(path, full, FileMode.CreateNew, FileAccess.Write, FileShare.None),
            StoreOpenMode.Replace => OpenReplacement(path, full),
            StoreOpenMode.Append => OpenFile(path, full, FileMode.Append, FileAccess.Write, FileShare.None),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null)
        });
    }

    /// <inheritdoc />
    public Task Delete(string path, CancellationToken cancellation = default)
    {
        if (LinkAt(path) is { } link)
        {
            Changeable(path, link.FullName);
            link.Delete();
            return Task.CompletedTask;
        }

        string full = Resolve(path);
        Changeable(path, full);

        if (full == Root || Path.GetPathRoot(full) == full)
        {
            throw new UnauthorizedAccessException("The folder itself cannot be deleted.");
        }

        if (File.Exists(full))
        {
            File.Delete(full);
        }
        else if (Directory.Exists(full))
        {
            DeleteTree(full, cancellation);
        }
        else
        {
            throw new FileNotFoundException($"'{path}' does not exist.");
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task CreateFolder(string path, CancellationToken cancellation = default)
    {
        string full = Resolve(path);
        Changeable(path, full);

        if (File.Exists(full))
        {
            throw new IOException($"'{path}' is a file, not a folder.");
        }

        EnsureFolder(Path.GetDirectoryName(full)!);
        Directory.CreateDirectory(full);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task Move(string from, string to, CancellationToken cancellation = default)
    {
        Relocate(from, this, to);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> TryMoveTo(string from, IStore target, string to, CancellationToken cancellation = default)
        => Task.FromResult(target is IDiskBacked backed && backed.Writable(to) is { } other && Relocate(from, other, to));

    /// <summary>
    /// Tells where a path really leads: made full from the folder, with every link on the way resolved.
    /// </summary>
    /// <param name="relative">The path.</param>
    /// <returns>The full path.</returns>
    /// <exception cref="UnauthorizedAccessException">The store is a sandbox and the path leads outside it.</exception>
    internal string Resolve(string relative)
        => Confine(relative, Full(relative));

    /// <summary>
    /// Tells whether a path really leads to something in the folder, or to the folder itself. It refuses nothing.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>Whether it does.</returns>
    internal bool Holds(string path)
        => IsInside(Canonical(Full(path)));

    /// <summary>
    /// Makes a path full from the folder, without looking at the links on the way.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The full path.</returns>
    internal string Full(string path)
    {
        string? alias = aliases?.FirstOrDefault(alias => path == alias || path.StartsWith(alias.EndsWith('/') ? alias : alias + "/", StringComparison.Ordinal));
        return Path.GetFullPath(Path.Combine(Root, alias is null ? path : path[alias.Length..].TrimStart('/')));
    }

    // The link a path names, where that is one, found without following it. The folder itself can be named by one too, which stays.
    private FileSystemInfo? LinkAt(string path)
    {
        string full = Path.TrimEndingDirectorySeparator(Full(path));

        if (Names.Contains(full) || Path.GetDirectoryName(full) is not { } parent)
        {
            return null;
        }

        string entry = Path.Combine(Confine(path, parent), Path.GetFileName(full));
        FileSystemInfo info = Directory.Exists(entry) ? new DirectoryInfo(entry) : new FileInfo(entry);
        return info.LinkTarget is null ? null : info;
    }

    private string Confine(string shown, string full)
    {
        string canonical = Canonical(full);
        return !sandbox || IsInside(canonical) ? canonical : throw new UnauthorizedAccessException($"'{shown}' is outside the folder.");
    }

    private bool IsInside(string full)
        => full == Root || full.StartsWith(Path.EndsInDirectorySeparator(Root) ? Root : Root + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private void Regular(string relative, string full)
    {
        if (full.ReadStatus() is { IsRegular: false } && !Directory.Exists(full))
        {
            throw new IOException($"'{relative}' is not a regular file but something like a pipe or a device, which cannot be read or written here.");
        }
    }

    private FileStream OpenRead(string relative, string full)
        => OpenFile(relative, full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan);

    private FileStream OpenFile(string relative, string full, FileMode mode, FileAccess access, FileShare share, FileOptions options = FileOptions.None, UnixFileMode? permissions = null)
    {
        FileStreamOptions how = new() { Mode = mode, Access = access, Share = share, Options = options | FileOptions.Asynchronous };

        if (permissions is { } given && mode == FileMode.CreateNew && !OperatingSystem.IsWindows())
        {
            how.UnixCreateMode = given;
        }

        FileStream stream = new(full, how);

        try
        {
            Confirm(relative, stream, mode, access != FileAccess.Read);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    // A link that was put into the path after it was checked leads the opening elsewhere, so what was opened is checked once more.
    private void Confirm(string relative, FileStream stream, FileMode mode, bool isChanging)
    {
        if (!sandbox)
        {
            return;
        }

        string? opened = OperatingSystem.IsLinux() ? new FileInfo(string.Create(CultureInfo.InvariantCulture, $"/proc/self/fd/{stream.SafeFileHandle.DangerousGetHandle()}")).LinkTarget : null;
        string real = opened ?? Canonical(stream.Name);

        if (IsInside(real) && !(isChanging && InGit(real)))
        {
            return;
        }

        if (mode == FileMode.CreateNew)
        {
            File.Delete(real);
        }

        throw new UnauthorizedAccessException($"'{relative}' is outside the folder.");
    }

    private Stream OpenReplacement(string relative, string full)
    {
        bool exists = File.Exists(full);
        UnixFileMode? permissions = null;

        if (exists)
        {
            // Refuses a file that may not be written, which a new one in its place would get around.
            using FileStream old = OpenFile(relative, full, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);

            if (!OperatingSystem.IsWindows())
            {
                permissions = File.GetUnixFileMode(old.SafeFileHandle) & (UnixFileMode)0x1FF;
            }
        }

        string beside = Beside(full);
        FileStream written;

        try
        {
            written = OpenFile(relative, beside, FileMode.CreateNew, FileAccess.Write, FileShare.None, FileOptions.None, permissions);
        }
        catch (Exception exception) when (exists && writesInPlace && exception is UnauthorizedAccessException or IOException { HResult: 30 })
        {
            // The folder takes no new file, or is read-only as a whole (error 30), while the file itself can be written.
            FileStream place = OpenFile(relative, full, FileMode.Open, FileAccess.Write, FileShare.None);
            place.SetLength(0);
            return place;
        }

        try
        {
            if (permissions is { } given && !OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(written.SafeFileHandle, given);
            }

            // A new file belongs to who writes it, so that of someone else gets the new content and keeps its place.
            (bool IsRegular, int User, int Group)? old = exists ? full.ReadStatus() : null;
            (bool IsRegular, int User, int Group)? made = exists ? beside.ReadStatus() : null;
            bool isOwn = old?.User == made?.User && old?.Group == made?.Group;
            return new ReplaceStream(written, () => Commit(relative, beside, full, isOwn), () => Discard(beside));
        }
        catch
        {
            written.Dispose();
            Discard(beside);
            throw;
        }
    }

    private void Commit(string relative, string beside, string full, bool isMoved)
    {
        try
        {
            if ((!isMoved && writesInPlace) || !TryReplace(beside, full))
            {
                if (!writesInPlace)
                {
                    throw new UnauthorizedAccessException($"'{relative}' cannot be replaced.");
                }

                using FileStream source = OpenRead(relative, beside);
                using FileStream target = OpenFile(relative, full, FileMode.Open, FileAccess.Write, FileShare.None);
                target.SetLength(0);
                source.CopyTo(target);
            }
        }
        finally
        {
            Discard(beside);
        }
    }

    private bool TryReplace(string beside, string full)
    {
        try
        {
            if (OperatingSystem.IsWindows() && File.Exists(full))
            {
                // Keeps the access rights and the attributes of the old file.
                File.Replace(beside, full, null, true);
            }
            else
            {
                File.Move(beside, full, true);
            }

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && File.Exists(beside) && File.Exists(full))
        {
            // Such as a file that is mounted by itself, or one of someone else in a folder where only its owner may replace it.
            return false;
        }
    }

    // A name in the same folder that is not taken, for what is not complete yet. What a crash left there under such a name is removed.
    private string Beside(string full)
    {
        string folder = Path.GetDirectoryName(full)!;

        try
        {
            foreach (FileSystemInfo left in new DirectoryInfo(folder).EnumerateFileSystemInfos($"{besidePrefix}*{besideSuffix}").Where(info => IsBeside(info.Name) && info.LastWriteTimeUtc < DateTime.UtcNow - besideLifetime))
            {
                Discard(left.FullName);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }

        return Path.Combine(folder, $"{besidePrefix}{Guid.NewGuid():N}{besideSuffix}");
    }

    private bool IsBeside(string name)
        => name.StartsWith(besidePrefix, StringComparison.Ordinal) && name.EndsWith(besideSuffix, StringComparison.Ordinal) && Guid.TryParseExact(name.AsSpan(besidePrefix.Length, Math.Max(0, name.Length - besidePrefix.Length - besideSuffix.Length)), "N", out _);

    private void Discard(string beside)
    {
        try
        {
            if (Directory.Exists(beside))
            {
                DeleteTree(beside);
            }
            else
            {
                File.Delete(beside);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    // A link is deleted and not entered.
    private void DeleteTree(string folder, CancellationToken cancellation = default)
    {
        foreach (FileSystemInfo info in new DirectoryInfo(folder).GetFileSystemInfos())
        {
            cancellation.ThrowIfCancellationRequested();

            if (info is DirectoryInfo && info.LinkTarget is null)
            {
                DeleteTree(info.FullName, cancellation);
            }
            else
            {
                info.Delete();
            }
        }

        Directory.Delete(folder);
    }

    private void Changeable(string relative, string full)
    {
        // The name as given counts as well as where it leads, so that a .git that is itself a link stays as it is.
        if (sandbox && (InGit(full) || InGit(Full(relative))))
        {
            throw new UnauthorizedAccessException($"'{relative}' is part of a .git folder, which cannot be changed from a sandbox.");
        }
    }

    // Windows and macOS take other spellings for the same folder: another case, trailing dots and spaces, a stream name, a short name and characters that are not shown.
    private bool InGit(string full)
        => Path.GetRelativePath(Root, full).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Select(segment => string.Concat(segment.Split(':')[0].Where(character => char.GetUnicodeCategory(character) != UnicodeCategory.Format)).TrimEnd('.', ' '))
            .Any(name => name.Equals(".git", StringComparison.OrdinalIgnoreCase) || name.Equals("git~1", StringComparison.OrdinalIgnoreCase));

    private bool Relocate(string from, DiskStore other, string to)
    {
        FileSystemInfo? link = LinkAt(from);
        string source = link?.FullName ?? Resolve(from);
        string destination = other.Resolve(to);
        Changeable(from, source);
        other.Changeable(to, destination);

        if (source == Root || Path.GetPathRoot(source) == source)
        {
            throw new UnauthorizedAccessException("The folder itself cannot be moved.");
        }

        // A link may not lead to the same elsewhere, so what it leads to is copied there.
        if (link is not null && other != this)
        {
            return false;
        }

        bool file = link is FileInfo || File.Exists(source);

        if (!file && !Directory.Exists(source))
        {
            throw new FileNotFoundException($"'{from}' does not exist.");
        }

        if (File.Exists(destination) || Directory.Exists(destination))
        {
            throw new IOException($"'{to}' already exists.");
        }

        if (!file && destination.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new IOException($"The folder '{from}' cannot be moved into itself.");
        }

        other.EnsureFolder(Path.GetDirectoryName(destination)!);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

        if (file)
        {
            File.Move(source, destination);
            return true;
        }

        try
        {
            Directory.Move(source, destination);
            return true;
        }
        catch (IOException) when (Directory.Exists(source) && !Directory.Exists(destination))
        {
            return false;
        }
    }

    private async Task CopyTree(string source, DiskStore other, string destination, List<string> ancestors, CancellationToken cancellation)
    {
        Directory.CreateDirectory(destination);

        foreach (FileSystemInfo info in new DirectoryInfo(source).EnumerateFileSystemInfos().Where(info => !IsBeside(info.Name)))
        {
            cancellation.ThrowIfCancellationRequested();
            string shown = Path.GetRelativePath(Root, info.FullName).Replace(Path.DirectorySeparatorChar, '/');
            string inside = Confine(shown, info.FullName);
            string copy = Path.Combine(destination, info.Name);

            if (!info.Attributes.HasFlag(FileAttributes.Directory))
            {
                await CopyFile(shown, inside, other, shown, copy, cancellation);
            }
            else if (ancestors.Contains(inside))
            {
                throw new IOException($"The folder '{shown}' is a link back to a folder that is being copied.");
            }
            else
            {
                ancestors.Add(inside);
                await CopyTree(inside, other, copy, ancestors, cancellation);
                ancestors.RemoveAt(ancestors.Count - 1);
            }
        }
    }

    private async Task CopyFile(string from, string source, DiskStore other, string to, string destination, CancellationToken cancellation)
    {
        Regular(from, source);
        bool made = false;

        try
        {
            await using FileStream read = OpenRead(from, source);
            UnixFileMode? permissions = OperatingSystem.IsWindows() ? null : File.GetUnixFileMode(read.SafeFileHandle);
            await using FileStream written = other.OpenFile(to, destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, FileOptions.None, permissions);
            made = true;

            if (!read.SafeFileHandle.TryCloneTo(written.SafeFileHandle))
            {
                await read.CopyToAsync(written, cancellation);
                await written.FlushAsync(cancellation);
            }

            if (permissions is { } given && !OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(written.SafeFileHandle, given);
            }

            File.SetLastWriteTimeUtc(written.SafeFileHandle, File.GetLastWriteTimeUtc(read.SafeFileHandle));
        }
        catch when (made)
        {
            other.Discard(destination);
            throw;
        }
    }

    private IEnumerable<StoreEntry> Enumerate(string path, string prefix, bool recursive, HashSet<string> visited, CancellationToken cancellation)
    {
        foreach (FileSystemInfo info in new DirectoryInfo(path).EnumerateFileSystemInfos().Where(info => !IsBeside(info.Name)))
        {
            cancellation.ThrowIfCancellationRequested();
            bool folder = info.Attributes.HasFlag(FileAttributes.Directory);
            yield return new StoreEntry(prefix + info.Name, folder) { IsLink = info.LinkTarget is not null };

            if (recursive && folder && Enter(info.FullName) is { } inside && visited.Add(inside))
            {
                foreach (StoreEntry nested in Enumerate(inside, $"{prefix}{info.Name}/", true, visited, cancellation))
                {
                    yield return nested;
                }
            }
        }
    }

    private string? Enter(string full)
    {
        try
        {
            return Confine(full, full);
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void EnsureFolder(string full)
    {
        for (string folder = full; folder != Root && folder.StartsWith(Root, StringComparison.Ordinal); folder = Path.GetDirectoryName(folder)!)
        {
            if (File.Exists(folder))
            {
                throw new IOException($"'{Path.GetRelativePath(Root, folder).Replace(Path.DirectorySeparatorChar, '/')}' is a file, not a folder.");
            }
        }
    }

    private string Canonical(string full, int depth = 0)
    {
        string current = Path.GetPathRoot(full)!;

        foreach (string segment in full[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);

            if (info.LinkTarget is not null && info.ResolveLinkTarget(true) is { } target)
            {
                // The target's own path may go through links as well, so it is resolved from its start; a loop of links resolves to nothing inside the root.
                current = depth < 40 ? Canonical(target.FullName, depth + 1) : throw new UnauthorizedAccessException("Too many symbolic links.");
            }
        }

        return current;
    }
}
