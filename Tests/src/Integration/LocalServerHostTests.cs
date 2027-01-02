namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class LocalServerHostTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly LocalServerHost host;

    public LocalServerHostTests()
        => host = new LocalServerHost(new TurnRunner()) { NumberFolder = temp.Path };

    public void Dispose()
    {
        host.Dispose();
        temp.Dispose();
    }

    private bool IsRunning(int process)
        => File.Exists($"/proc/{process}/stat") && !File.ReadAllText($"/proc/{process}/stat").Contains(") Z ", StringComparison.Ordinal);

    private Task Start(string address, string command, Func<bool> answers)
        => host.Start(new Uri(address), command, new Dictionary<string, string?>(), _ => Task.FromResult(answers())).WaitAsync(TimeSpan.FromSeconds(30));

    [Fact]
    public async Task WhatACommandLeavesRunning_IsEndedAlsoWhenAnotherWasStartedWhileItStillRan()
    {
        string left = temp.Combine("left.txt");
        bool isServing = false;
        Task first = Start("http://127.0.0.1:1", $"sleep 2; sleep 600 >/dev/null 2>&1 & echo $! > '{left}'", () => isServing);
        await Start("http://127.0.0.1:2", "sleep 600", () => true);
        await PromptAssert.Eventually(() => File.Exists(left) && File.ReadAllText(left).EndsWith('\n'));
        int process = int.Parse(await File.ReadAllTextAsync(left), CultureInfo.InvariantCulture);
        // Long enough for the command itself to be over.
        await Task.Delay(500);
        isServing = true;
        await first;
        Assert.True(IsRunning(process));

        host.Dispose();

        await PromptAssert.Eventually(() => !IsRunning(process));
    }

    [Fact]
    public async Task AStart_LeavesNoFileBehind()
    {
        string started = temp.Combine("started.txt");

        await Start("http://127.0.0.1:1", $"echo > '{started}'; sleep 600", () => File.Exists(started));

        Assert.Empty(Directory.EnumerateFiles(temp.Path, "*.pid"));
    }
}
