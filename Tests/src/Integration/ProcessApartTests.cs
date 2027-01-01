namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class ProcessApartTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly ShellProcess shell = new();

    public void Dispose()
        => temp.Dispose();

    [Fact]
    public async Task ShellCommand_RunsInItsOwnSessionBelowAProcessThatIsNotThisOne()
    {
        (string output, int exit) = await Run(shell.Start(temp.Path, "echo $$; ps -o pgid= -p $$; echo $PPID"));

        AssertApart(output, exit);
    }

    [Fact]
    public async Task ToolProcess_RunsInItsOwnSessionBelowAProcessThatIsNotThisOne()
    {
        ProcessStartInfo start = new(temp.Script("tool", "echo $$\nps -o pgid= -p $$\necho $PPID"));

        List<string> lines = await new TurnRunner().Exchange("Fake", start, [], true).ToListAsync();

        AssertApart(string.Join('\n', lines), 0);
    }

    [Fact]
    public async Task Apart_WithoutPerl_StillSeparatesTheProgram()
    {
        ProcessStartInfo start = new ProcessStartInfo(temp.Script("tool", "echo $$; ps -o pgid= -p $$; echo $PPID; echo \"$1\"")) { RedirectStandardOutput = true, ArgumentList = { "two words" } }.Apart(perl: temp.Combine("no-perl"));

        using Process process = Process.Start(start)!;
        string output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();

        AssertApart(output, process.ExitCode);
        Assert.Equal("two words", Lines(output)[3]);
    }

    [Theory]
    [InlineData("exit 3", 3)]
    [InlineData("kill -TERM $$", 143)]
    public async Task ShellCommand_KeepsItsExitCode(string command, int expected)
    {
        (_, int exit) = await Run(shell.Start(temp.Path, command));

        Assert.Equal(expected, exit);
    }

    [Fact]
    public async Task ShellCommand_SeesNoVariableOfTheWrapper()
    {
        (string output, _) = await Run(shell.Start(temp.Path, "echo \"${PERL_BADLANG-unset}\""));

        Assert.Equal(Environment.GetEnvironmentVariable("PERL_BADLANG") ?? "unset", output.Trim());
    }

    [Theory]
    [InlineData("INT")]
    [InlineData("TERM")]
    public async Task SignalToTheWaitingProcess_IsPassedToTheCommand(string signal)
    {
        using IShellCommand command = shell.Start(temp.Path, $"trap 'echo got; exit 7' {signal}; echo ready; while :; do sleep 0.05; done");
        Process process = command.Process;
        Assert.Equal("ready", await process.StandardOutput.ReadLineAsync());

        using (Process kill = Process.Start("/bin/sh", ["-c", $"kill -{signal} {process.Id}"]))
        {
            await kill.WaitForExitAsync();
        }

        (string output, int exit) = await Run(command);

        Assert.Equal("got", output.Trim());
        Assert.Equal(7, exit);
    }

    [Fact]
    public async Task Stop_EndsTheCommandAndWhatItStarted()
    {
        using IShellCommand command = shell.Start(temp.Path, "sleep 300 & echo $!; wait");
        int child = int.Parse((await command.Process.StandardOutput.ReadLineAsync())!, CultureInfo.InvariantCulture);

        command.Stop();
        await command.Process.WaitForExitAsync();

        await AssertEnds(child);
    }

    [Fact]
    public async Task Stop_EndsWhatLostItsParent()
    {
        using IShellCommand command = shell.Start(temp.Path, "(sleep 300 & echo $!); sleep 300");
        int orphan = int.Parse((await command.Process.StandardOutput.ReadLineAsync())!, CultureInfo.InvariantCulture);

        command.Stop();
        await command.Process.WaitForExitAsync();

        await AssertEnds(orphan);
    }

    [Fact]
    public async Task WhatACommandLeavesRunning_RunsOnUntilTheTasksAreClosed()
    {
        PromptTasks tasks = new();
        PromptTool tool = new ShellTools { PipeGrace = TimeSpan.Zero }.Create(temp.Path, tasks);
        await tool.Run(JsonSerializer.SerializeToElement(new { command = $"sleep 300 >/dev/null 2>&1 & echo $! > {temp.Combine("foreground")}" }), default);
        tasks.StartCommand(temp.Path, $"sleep 300 >/dev/null 2>&1 & echo $! > {temp.Combine("background")}", 60);
        await tasks.Wait(["task-1"], 60, default);
        int[] left = [.. new[] { "foreground", "background" }.Select(name => int.Parse(File.ReadAllText(temp.Combine(name)), CultureInfo.InvariantCulture))];

        Assert.All(left, pid => Assert.True(Alive(pid)));
        await tasks.DisposeAsync();

        foreach (int pid in left)
        {
            await AssertEnds(pid);
        }
    }

    [Fact]
    public async Task ACommandThatRunsOutOfTime_TakesWhatItPutInTheBackgroundAlong()
    {
        PromptTool tool = new ShellTools().Create(temp.Path, new PromptTasks());

        await tool.Run(JsonSerializer.SerializeToElement(new { command = $"(sleep 300 & echo $! > {temp.Combine("pid")}); sleep 300", timeout_seconds = 1 }), default);

        await AssertEnds(int.Parse(File.ReadAllText(temp.Combine("pid")), CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task ACommandCutOffFromTheProcessThatWaitsForIt_IsEnded()
    {
        PromptTasks tasks = new();
        PromptTool tool = new ShellTools { PipeGrace = TimeSpan.Zero }.Create(temp.Path, tasks);

        await tool.Run(JsonSerializer.SerializeToElement(new { command = $"echo $$ > {temp.Combine("pid")}; kill -9 $PPID; sleep 300" }), default);

        await AssertEnds(int.Parse(File.ReadAllText(temp.Combine("pid")), CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task AGroupWhoseNumberBelongsToAnotherProcess_IsNotEnded()
    {
        using IShellCommand other = shell.Start(temp.Path, "echo $$; sleep 300");
        string number = (await other.Process.StandardOutput.ReadLineAsync())!;
        File.WriteAllText(temp.Combine("pid"), number);

        Assert.False(new ProcessGroup(temp.Combine("pid")).IsRunning);
        other.Stop();
    }

    [Fact]
    public async Task ACommand_LeavesNoFileThatNamesItsGroup()
    {
        string[] before = Directory.GetFiles(Path.GetTempPath(), "liveai-*.pid");

        using (IShellCommand command = shell.Start(temp.Path, "true"))
        {
            await command.Process.WaitForExitAsync();
        }

        Assert.Empty(Directory.GetFiles(Path.GetTempPath(), "liveai-*.pid").Except(before));
    }

    [Fact]
    public void Apart_WithNeitherPerlNorSetsid_LeavesTheProgramAsItIs()
    {
        string program = temp.Script("tool", "true");

        ProcessStartInfo start = new ProcessStartInfo(program).Apart(perl: temp.Combine("no-perl"), setsid: temp.Combine("no-setsid"));

        Assert.Equal(program, start.FileName);
        Assert.Empty(start.ArgumentList);
    }

    [Theory]
    [InlineData("sh")]
    [InlineData("/there/is/no/such/program")]
    public void Apart_WithoutAFullPathOfAProgram_LeavesItAsItIs(string program)
        => Assert.Equal(program, new ProcessStartInfo(program).Apart().FileName);

    private void AssertApart(string output, int exit)
    {
        string[] lines = Lines(output);
        using Process current = Process.GetCurrentProcess();

        Assert.Equal(0, exit);
        Assert.Equal(lines[0], lines[1]);
        Assert.NotEqual(current.Id.ToString(CultureInfo.InvariantCulture), lines[2]);
    }

    private string[] Lines(string output)
        => output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private async Task<(string Output, int Exit)> Run(IShellCommand started)
    {
        using IShellCommand command = started;
        Process process = command.Process;
        string output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (output, process.ExitCode);
    }

    private async Task AssertEnds(int pid)
    {
        for (int attempt = 0; attempt < 400 && Alive(pid); attempt++)
        {
            await Task.Delay(50);
        }

        Assert.False(Alive(pid));
    }

    private bool Alive(int pid)
    {
        try
        {
            return !Process.GetProcessById(pid).HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
