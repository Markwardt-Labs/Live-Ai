namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class IgnoredFilesTests : IDisposable
{
    private readonly TempFolder temp = new();

    public void Dispose()
        => temp.Dispose();

    [Fact]
    public async Task WhatIsLeftOut_IsWhatGitLeavesOut()
    {
        Write(".gitignore", "*.log\n!keep.log\nbuild/\n/root.txt\nlogs/**/debug.txt\ndoc/*.md\ntemp?\n[Bb]in/\nsecret/*\n!secret/public\nlink\n\\#hash\ncache/**\n!cache/keep\n");
        Write("src/.gitignore", "!wanted.log\n/local.txt\n**/gen/**\n*.g.cs\n!important.g.cs\n");

        foreach (string path in new[] { "a.log", "keep.log", "root.txt", "src/root.txt", "build/out.bin", "src/build/x", "logs/debug.txt", "logs/a/b/debug.txt", "logs/a/other.txt", "doc/a.md", "doc/deep/b.md", "src/doc/c.md", "temp1", "temporary", "Bin/x", "src/bin/y", "secret/a", "secret/public/b", "#hash", "cache/keep", "cache/drop", "src/wanted.log", "src/other.log", "src/local.txt", "src/deep/local.txt", "src/gen/a.cs", "src/deep/gen/b/c.cs", "src/a.g.cs", "src/important.g.cs", "gen/d.cs" })
        {
            Write(path, "x");
        }

        await Git("init", "-q");
        List<string> expected = [.. (await Git("-c", "core.excludesFile=/dev/null", "ls-files", "--others", "--exclude-standard")).Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal)];

        List<string> walked = await new FolderWalker().Walk(DiskStore.Open(temp.Path), string.Empty, null, true).ToListAsync();

        Assert.Equal(expected, walked.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("../sibling", "../sibling/b.txt,../sibling/build/a.txt")]
    [InlineData("..", "../sibling/b.txt,../sibling/build/a.txt,../ws/kept.txt")]
    public async Task APathThatClimbsOutOfTheWorkspace_IsNotHeldToItsRules(string path, string expected)
    {
        Write("ws/.gitignore", "build/\n.gitignore\n");
        Write("ws/kept.txt", "x");
        Write("ws/build/out.txt", "x");
        Write("sibling/b.txt", "x");
        Write("sibling/build/a.txt", "x");
        await using PromptSessionFiles files = Session();

        List<string> walked = await new FolderWalker().Walk(files.View(false).Files, path, null, true).ToListAsync();

        Assert.Equal(expected.Split(','), walked.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EverySpellingOfAFolderInTheWorkspace_IsHeldToTheSameRules(bool isSandboxed)
    {
        Write("ws/.gitignore", "build/\n");
        Write("ws/sub/b.txt", "x");
        Write("ws/sub/build/a.txt", "x");
        string workspace = temp.Combine("ws");
        await using PromptSessionFiles files = Session();
        IStore store = files.View(isSandboxed).Files;
        FolderWalker walker = new();

        foreach (string path in new[] { "sub", $"{workspace}/sub", "../ws/sub" })
        {
            List<string> walked = await walker.Walk(store, path, null, true).ToListAsync();

            Assert.Equal([$"{path}/b.txt"], walked);
        }

        Assert.Equal([$"{workspace}/.gitignore", $"{workspace}/sub/b.txt"], await walker.Walk(store, workspace, null, true).ToListAsync());
        Assert.Empty(await walker.Walk(store, $"{workspace}/sub/build", null, true).Where(file => !file.EndsWith("a.txt", StringComparison.Ordinal)).ToListAsync());
    }

    [Fact]
    public async Task APathThatClimbsOutOfASandbox_IsStillRefused()
    {
        Write("ws/kept.txt", "x");
        await using PromptSessionFiles files = Session();

        UnauthorizedAccessException refused = await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await new FolderWalker().Walk(files.View(true).Files, "..", null, true).ToListAsync());

        Assert.Contains("'..'", refused.Message);
    }

    // The stores as a session has them, over the folder ws.
    private PromptSessionFiles Session()
        => new(temp.Combine("ws"), new StoragePool(TimeProvider.System, new PromptStorageSettings(), null), ".liveai-session", ".liveai-temp");

    private async Task<string> Git(params string[] arguments)
    {
        ProcessStartInfo start = new("git") { WorkingDirectory = temp.Path, RedirectStandardOutput = true };

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        string output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.Equal(0, process.ExitCode);
        return output;
    }

    private void Write(string path, string text)
    {
        string full = temp.Combine(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }
}
