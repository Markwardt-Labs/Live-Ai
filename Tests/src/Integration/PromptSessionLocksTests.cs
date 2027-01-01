namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class PromptSessionLocksTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly Guid id = Guid.NewGuid();

    private string File => temp.Combine($"Locks/{id:N}");

    public void Dispose()
        => temp.Dispose();

    private PromptSessionLocks Locks(Action<string, string>? report = null)
        => new(temp.Combine("Locks"), report);

    [Fact]
    public async Task Take_OfASessionThatIsOpen_Fails_AlsoForAnotherObjectOverTheSameFolder()
    {
        PromptSessionLocks locks = Locks();
        using IPromptSessionLock hold = await locks.Take(id);

        Assert.Contains(id.ToString("N"), (await Assert.ThrowsAsync<PromptException>(() => locks.Take(id))).Message);
        await Assert.ThrowsAsync<PromptException>(() => Locks().Take(id));
        await Assert.ThrowsAsync<PromptException>(() => Locks().Take(id, true));
    }

    [Fact]
    public async Task Take_AfterTheLockWasLetGo_Succeeds_AndLeavesNoFile()
    {
        PromptSessionLocks locks = Locks();
        (await locks.Take(id)).Dispose();

        Assert.False(System.IO.File.Exists(File));
        (await locks.Take(id)).Dispose();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Take_OfASessionThatIsBeingClosedOrWorkedOn_Waits(bool isBrief)
    {
        PromptSessionLocks locks = Locks();
        IPromptSessionLock hold = await locks.Take(id, isBrief);

        if (!isBrief)
        {
            hold.End();
        }

        Task<IPromptSessionLock> next = Locks().Take(id);
        Task settled = locks.Settle(id);
        await Task.Delay(50);
        Assert.False(next.IsCompleted || settled.IsCompleted);
        hold.Dispose();

        (await next).Dispose();
        await settled;
    }

    [Fact]
    public async Task Take_ThatWaits_CanBeCancelled()
    {
        PromptSessionLocks locks = Locks();
        using IPromptSessionLock hold = await locks.Take(id, true);
        using CancellationTokenSource cancellation = new();
        Task<IPromptSessionLock> next = locks.Take(id, false, cancellation.Token);

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next);
    }

    [Fact]
    public async Task Settle_DoesNotWaitForASessionThatStaysOpen()
    {
        PromptSessionLocks locks = Locks();
        using IPromptSessionLock hold = await locks.Take(id);

        Assert.True(locks.Settle(id).IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Find_GivesTheSessionOnlyToTheObjectTheLockWasTakenFrom()
    {
        IPromptSession session = Mock.Of<IPromptSession>();
        PromptSessionLocks locks = Locks();
        using IPromptSessionLock hold = await locks.Take(id);
        hold.Session = session;

        Assert.Same(session, locks.Find(id));
        Assert.Null(Locks().Find(id));
        Assert.Null(locks.Find(Guid.NewGuid()));
    }

    [Fact]
    public async Task Take_KeepsAnotherProcessOut_AndIsKeptOutByOne()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        PromptSessionLocks locks = Locks();

        using (await locks.Take(id))
        {
            using Process refused = Process.Start("flock", ["-n", File, "true"]);
            await refused.WaitForExitAsync();
            Assert.Equal(1, refused.ExitCode);
        }

        using Process other = Process.Start(new ProcessStartInfo("flock", [File, "sh", "-c", "echo held; read line"]) { RedirectStandardInput = true, RedirectStandardOutput = true })!;
        Assert.Equal("held", await other.StandardOutput.ReadLineAsync());
        await Assert.ThrowsAsync<PromptException>(() => locks.Take(id));
        other.StandardInput.Close();
        await other.WaitForExitAsync();

        (await locks.Take(id)).Dispose();
    }

    [Fact]
    public async Task Take_WhereNoFileCanBeMade_StillKeepsTheSessionsOfTheProcessApartAndSaysSo()
    {
        await System.IO.File.WriteAllTextAsync(temp.Combine("Locks"), string.Empty);
        List<string> reports = [];
        PromptSessionLocks locks = Locks((_, message) => reports.Add(message));

        using IPromptSessionLock hold = await locks.Take(id);

        Assert.Single(reports);
        await Assert.ThrowsAsync<PromptException>(() => locks.Take(id));
    }
}
