namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class ProcessHostTests : IDisposable
{
    private readonly TempFolder temp = new();

    public void Dispose()
        => temp.Dispose();

    private Process Start(string body)
        => Process.Start(new ProcessStartInfo(temp.Script("tool", body)) { WorkingDirectory = temp.Path, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!;

    [Fact]
    public async Task Stop_EndsTheProcessAndWhatItStarted()
    {
        using Process process = Start("sleep 300 &\necho $!\nwait");
        await using ProcessHost host = new("Fake", process);
        int child = int.Parse((await process.StandardOutput.ReadLineAsync())!, CultureInfo.InvariantCulture);
        Assert.True(host.IsRunning);

        host.Stop();

        Assert.False(host.IsRunning);
        await process.WaitForExitAsync();
        await WaitFor(() => !Alive(child));
        Assert.False(Alive(child));
    }

    [Fact]
    public async Task Ended_TellsTheErrorOutputAlsoOfAProcessThatClosesItsOutputFirst()
    {
        using Process process = Start("exec >&-\nsleep 0.3\necho 'it broke' >&2\nexit 3");
        await using ProcessHost host = new("Fake", process);
        Assert.Null(await process.StandardOutput.ReadLineAsync());

        PromptFailure failure = await host.Ended();

        Assert.Equal((PromptFailureKind.Unknown, "it broke"), (failure.Kind, failure.Message));
        Assert.True(host.HasDied);
    }

    [Fact]
    public async Task Ended_OfAProcessThatStaysOrSaysNothing_NamesTheTool()
    {
        using Process silent = Start("exit 1");
        await using ProcessHost first = new("Fake", silent);
        Assert.Equal("Fake stopped.", (await first.Ended()).Message);

        using Process staying = Start("echo noise >&2\nexec >&-\nsleep 300");
        await using ProcessHost second = new("Fake", staying);
        Assert.Equal("Fake stopped.", (await second.Ended().WaitAsync(TimeSpan.FromSeconds(10))).Message);
        Assert.True(second.IsRunning);
        second.Stop();
    }

    [Fact]
    public async Task Unanswered_EndsTheProcess()
    {
        using Process process = Start("sleep 300");
        await using ProcessHost host = new("Fake", process);

        Assert.Equal("Fake did not answer a request in time.", host.Unanswered().Message);
        await host.Ended();

        Assert.False(host.HasDied);

        Assert.False(host.IsRunning);
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task DisposeAsync_LetsTheProcessFinishOnceItsInputIsClosed()
    {
        ProcessHost host = new("Fake", Start("cat > /dev/null\nsleep 0.3\necho done > \"$PWD/done\""));

        await Task.WhenAll(host.DisposeAsync().AsTask(), host.DisposeAsync().AsTask());

        Assert.True(File.Exists(temp.Combine("done")));
        Assert.False(host.IsRunning);
        host.Stop();
    }

    [Fact]
    public async Task DisposeAsync_EndsAProcessThatStays()
    {
        Process process = Start("echo $$\nexec sleep 300");
        ProcessHost host = new("Fake", process);
        int pid = int.Parse((await process.StandardOutput.ReadLineAsync())!, CultureInfo.InvariantCulture);

        await host.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(20));

        await WaitFor(() => !Alive(pid));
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

    private async Task WaitFor(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 400 && !condition(); attempt++)
        {
            await Task.Delay(50);
        }
    }
}
