namespace Markwardt.LiveAi.Tests.Unit;

public sealed class ToolProgramTests : IDisposable
{
    private readonly string npm = """
        @ECHO off
        GOTO start
        :find_dp0
        SET dp0=%~dp0
        EXIT /b
        :start
        SETLOCAL
        CALL :find_dp0

        IF EXIST "%dp0%\node.exe" (
          SET "_prog=%dp0%\node.exe"
        ) ELSE (
          SET "_prog=node"
          SET PATHEXT=%PATHEXT:;.JS;=;%
        )

        endLocal & goto #_undefined_# 2>NUL || title %COMSPEC% & "%_prog%"  "%dp0%\node_modules\tool\cli.js" %*
        """;

    private readonly TempFolder temp = new();

    public void Dispose()
        => temp.Dispose();

    private string Put(string name, string content = "", bool executable = true)
    {
        string path = temp.Combine(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);

        if (executable && !OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }

    private ToolProgram Windows(params string[] folders)
        => new(true, string.Join(';', folders.Select(temp.Combine)), ".COM;.EXE;.BAT;.CMD");

    [Fact]
    public void Find_OfAName_TakesTheFirstProgramOnThePathThatCanBeRun()
    {
        Put("a/tool", executable: false);
        string expected = Put("b/tool");
        Put("c/tool");

        ToolCommand found = new ToolProgram(false, $"{temp.Combine("a")}:{temp.Combine("b")}:{temp.Combine("c")}").Find("Tool", "tool");

        Assert.Equal(expected, found.Path);
        Assert.Empty(found.Arguments);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("bin")]
    [InlineData("::.:bin")]
    public void Find_OfAName_NeverLooksInTheCurrentFolder(string path)
    {
        string name = $"liveai-{Guid.NewGuid():N}";
        string here = Path.GetFullPath(name);
        File.WriteAllText(here, "#!/bin/sh");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(here, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        try
        {
            PromptException exception = Assert.Throws<PromptException>(() => new ToolProgram(false, path).Find("Tool", name));

            Assert.StartsWith($"Tool could not be started ('{name}')", exception.Message);
            Assert.Equal(PromptFailureKind.ToolMissing, exception.Failure.Kind);
        }
        finally
        {
            File.Delete(here);
        }
    }

    [Fact]
    public void Find_OfAPath_TakesItAsGivenAlsoFromTheCurrentFolder()
    {
        string path = Put("own/tool");
        ToolProgram programs = new(false, string.Empty);

        Assert.Equal(path, programs.Find("Tool", path).Path);
        Assert.Equal(path, programs.Find("Tool", Path.GetRelativePath(Directory.GetCurrentDirectory(), path)).Path);
        Assert.Throws<PromptException>(() => programs.Find("Tool", temp.Combine("own/missing")));
        Assert.Throws<PromptException>(() => programs.Find("Tool", string.Empty));
    }

    [Fact]
    public void Find_OnWindows_TakesOnlyFilesWithAnExtensionOfAProgram()
    {
        Put("a/tool", "#!/bin/sh");
        string expected = Put("b/tool.exe");

        Assert.Equal(expected, Windows("a", "b").Find("Tool", "tool").Path);
        Assert.Equal(expected, Windows("a", "b").Find("Tool", "tool.exe").Path);
        Assert.Equal(expected, Windows().Find("Tool", temp.Combine("b/tool")).Path);
    }

    [Fact]
    public void Find_OfABatchFileOfNpm_StartsTheScriptWithNodeInstead()
    {
        Put("npm/tool", "#!/bin/sh");
        Put("npm/tool.cmd", npm);
        string script = Put("npm/node_modules/tool/cli.js");
        string node = Put("node/node.exe");

        ToolCommand found = Windows("npm", "node").Find("Tool", "tool");

        Assert.Equal(node, found.Path);
        Assert.Equal([script], found.Arguments);

        string beside = Put("npm/node.exe");
        Assert.Equal(beside, Windows("npm", "node").Find("Tool", "tool").Path);
    }

    [Fact]
    public void Find_OfABatchFileOfNpm_KeepsTheOptionsOfNode()
    {
        Put("npm/tool.cmd", npm.Replace("\"%_prog%\"  ", "\"%_prog%\" --no-warnings --max-old-space-size=8192 "));
        string script = Put("npm/node_modules/tool/cli.js");
        Put("npm/node.exe");

        Assert.Equal(["--no-warnings", "--max-old-space-size=8192", script], Windows("npm").Find("Tool", "tool").Arguments);
    }

    [Theory]
    [InlineData("\"%dp0%\\node_modules\\tool\\bin\\tool.exe\"   %*")]
    [InlineData("@\"%~dp0\\node_modules\\tool\\bin\\tool.exe\"   %*")]
    public void Find_OfABatchFileOfNpmForAProgram_StartsTheProgramItself(string line)
    {
        Put("npm/tool.cmd", $"@ECHO off\r\n{line}\r\n");
        string program = Put("npm/node_modules/tool/bin/tool.exe");

        ToolCommand found = Windows("npm").Find("Tool", "tool");

        Assert.Equal(program, found.Path);
        Assert.Empty(found.Arguments);
    }

    [Theory]
    [InlineData("@echo hello %*")]
    [InlineData("\"%dp0%\\node_modules\\tool\\gone.exe\" %*")]
    [InlineData("SET \"_prog=bash\"\r\n\"%_prog%\"  \"%dp0%\\node_modules\\tool\\cli.js\" %*")]
    public void Find_OfAnotherBatchFile_SaysWhatToDo(string content)
    {
        Put("npm/tool.cmd", content);
        Put("npm/node_modules/tool/cli.js");
        Put("npm/node.exe");

        PromptException exception = Assert.Throws<PromptException>(() => Windows("npm").Find("Tool", "tool"));

        Assert.Contains("batch file", exception.Message);
        Assert.Contains("tool.cmd", exception.Message);
    }
}
