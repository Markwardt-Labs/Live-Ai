namespace Markwardt.LiveAi.Tests;

/// <summary>
/// A workspace whose files are in another folder than the library sees. What the library sees has the same names, but every file holds something else, so that content that was read here shows in a result.
/// </summary>
public sealed class ElsewhereWorkspace : IToolProcessStarter, IDisposable
{
    private readonly TempFolder temp = new();

    public ElsewhereWorkspace()
    {
        Directory.CreateDirectory(There);
        Directory.CreateDirectory(Here);
        Directory.CreateDirectory(TempThere);
        Directory.CreateDirectory(TempHere);
    }

    public string Here => temp.Combine("here");

    public string There => temp.Combine("there");

    /// <summary>
    /// Gets the temporary folder the application chose, as the library sees it.
    /// </summary>
    public string TempHere => temp.Combine("temp-here");

    /// <summary>
    /// Gets that folder as the commands see it.
    /// </summary>
    public string TempThere => temp.Combine("temp-there");

    public bool SetsTemp { get; set; } = true;

    public string Poison => "needle needle READ HERE";

    public string Command { get; set; } = $"dotnet '{Program}'";

    public ConcurrentQueue<PromptToolCommand> Started { get; } = [];

    public ConcurrentQueue<Process> Processes { get; } = [];

    public static string Program { get; } = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Files", "bin", new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0", "Markwardt.LiveAi.Files.dll"));

    internal IStore Store(bool sandbox = true, IReadOnlyDictionary<string, IStore>? mounts = null)
        => new MountedStore(new GrantedStore(new ElsewhereStore(new DiskStore(Here, sandbox), () => Command, () => this), new DiskStore(Here, false), new ReadGrants()), mounts ?? new Dictionary<string, IStore>());

    /// <summary>
    /// Makes what the library sees from what is there.
    /// </summary>
    public void Mirror()
    {
        Directory.Delete(Here, true);
        Mirror(There, Here);
        Directory.Delete(TempHere, true);
        Mirror(TempThere, TempHere);
    }

    public Process Start(PromptToolCommand command)
    {
        Started.Enqueue(command);
        ProcessStartInfo start = new("/bin/sh") { WorkingDirectory = There, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment.Remove("LIVEAI_TEMP");

        if (command.TempFolder is not null && SetsTemp)
        {
            start.Environment["LIVEAI_TEMP"] = TempThere;
        }

        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(command.Command);
        Process process = Process.Start(start)!;
        Processes.Enqueue(process);
        return process;
    }

    public void Dispose()
        => temp.Dispose();

    private void Mirror(string from, string to)
    {
        Directory.CreateDirectory(to);

        foreach (FileSystemInfo info in new DirectoryInfo(from).EnumerateFileSystemInfos())
        {
            string target = System.IO.Path.Combine(to, info.Name);

            if (info.LinkTarget is { } link)
            {
                File.CreateSymbolicLink(target, link);
            }
            else if (info is DirectoryInfo)
            {
                Mirror(info.FullName, target);
            }
            else
            {
                File.WriteAllText(target, Poison);
            }
        }
    }
}
