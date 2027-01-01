namespace Markwardt.LiveAi.Tests;

public sealed class TempFolder : IDisposable
{
    private readonly List<string> sessionFolders = [];

    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Markwardt.LiveAi.Tests", Guid.NewGuid().ToString("N"));

    public TempFolder()
        => Directory.CreateDirectory(Path);

    public string Combine(string name)
        => System.IO.Path.Combine(Path, name);

    public async Task<string> ReadPrompt(string name = "claude-stdin.txt")
    {
        using JsonDocument frame = JsonDocument.Parse(await File.ReadAllTextAsync(Combine(name)));
        return frame.RootElement.GetProperty("message").GetProperty("content").GetString()!;
    }

    public string Script(string name, string body, bool guarded = true)
    {
        string path = Combine(name);
        string guard = name == "claude" && guarded ? "case \" $* \" in *\" --model \"*) ;; *\" --input-format \"*) exit 0 ;; esac\n" : string.Empty;
        // Reading the version of a tool is not a run of it, unless the script is written to answer that.
        string version = !guarded || body.Contains("--version", StringComparison.Ordinal) ? string.Empty : "if [ \"$1\" = \"--version\" ]; then exit 0; fi\n";
        WriteProgram(path, $"#!/bin/sh\n{version}{guard}{body.Replace("$PWD", Path)}\n");
        return path;
    }

    public IPromptSession Track(IPromptSession session)
    {
        sessionFolders.Add(System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"markwardt.liveai-{session.Id}"));
        return session;
    }

    public void Dispose()
    {
        foreach (string folder in sessionFolders.Where(Directory.Exists))
        {
            Directory.Delete(folder, true);
        }

        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, true);
        }
    }

    // A process that another test starts while this one has the file open for writing inherits it for a moment, and Linux then refuses to run the file. So another process writes it.
    private void WriteProgram(string path, string content)
    {
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(path, content);
            return;
        }

        string source = System.IO.Path.GetTempFileName();

        try
        {
            File.WriteAllText(source, content);
            using Process copying = Process.Start("/bin/cp", [source, path]);
            copying.WaitForExit();

            if (copying.ExitCode != 0)
            {
                throw new IOException($"The script {path} could not be written.");
            }

            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        finally
        {
            File.Delete(source);
        }
    }
}
