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
        using Process process = shell.Start(temp.Path, $"trap 'echo got; exit 7' {signal}; echo ready; while :; do sleep 0.05; done");
        Assert.Equal("ready", await process.StandardOutput.ReadLineAsync());

        using (Process kill = Process.Start("/bin/sh", ["-c", $"kill -{signal} {process.Id}"]))
        {
            await kill.WaitForExitAsync();
        }

        (string output, int exit) = await Run(process);

        Assert.Equal("got", output.Trim());
        Assert.Equal(7, exit);
    }

    [Fact]
    public async Task Stop_EndsTheCommandAndWhatItStarted()
    {
        using Process process = shell.Start(temp.Path, "sleep 300 & echo $!; wait");
        int child = int.Parse((await process.StandardOutput.ReadLineAsync())!, CultureInfo.InvariantCulture);

        shell.Stop(process);
        await process.WaitForExitAsync();

        for (int attempt = 0; attempt < 400 && Alive(child); attempt++)
        {
            await Task.Delay(50);
        }

        Assert.False(Alive(child));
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
    [InlineData("there-is-no-such-program")]
    [InlineData("/there/is/no/such/program")]
    public void Apart_WithAMissingProgram_LeavesItForTheStartToReport(string program)
        => Assert.Equal(program, new ProcessStartInfo(program).Apart().FileName);

    [Fact]
    public void Apart_FindsAProgramOnThePath()
    {
        ProcessStartInfo start = new ProcessStartInfo("sh").Apart();

        Assert.Equal("/usr/bin/perl", start.FileName);
        Assert.EndsWith("/sh", start.ArgumentList[^1]);
    }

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

    private async Task<(string Output, int Exit)> Run(Process process)
    {
        string output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (output, process.ExitCode);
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
