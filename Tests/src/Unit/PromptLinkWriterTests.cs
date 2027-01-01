namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptLinkWriterTests
{
    private readonly Mock<IPromptSessionStore> store = new();

    private readonly Mock<IPromptEngine> engine = new();

    private readonly ConcurrentQueue<PromptSessionLink> saved = new();

    private readonly ConcurrentQueue<string> reports = new();

    private readonly PromptSessionRecord record;

    private readonly PromptSessionSettings settings;

    private readonly PromptLinkWriter writer;

    public PromptLinkWriterTests()
    {
        record = new PromptSessionRecordBuilder().Build(engine.Object);
        record = new PromptSessionSettings(record, []).Snapshot().ApplyTo(record);
        settings = new PromptSessionSettings(record, []);
        store.Setup(mock => mock.Find(record.Id, It.IsAny<CancellationToken>())).ReturnsAsync(record.ToLink());
        Saving(_ => Task.CompletedTask);
        writer = new PromptLinkWriter(record, record, store.Object, settings.Snapshot, reports.Enqueue);
    }

    private void Saving(Func<PromptSessionLink, Task> save)
        => store.Setup(mock => mock.Save(It.IsAny<PromptSessionLink>(), It.IsAny<CancellationToken>())).Returns(async (PromptSessionLink link, CancellationToken _) =>
        {
            await save(link);
            saved.Enqueue(link);
        });

    private PromptStoredTask Running(string id)
        => new() { Id = id, Description = "build", State = PromptStoredTaskState.Running };

    [Fact]
    public async Task Write_StoresOnlyWhatDiffersFromTheFile()
    {
        await writer.Write();
        Assert.Empty(saved);

        writer.Update(current => current with { AiSessionId = "abc" });
        await writer.Write();
        await writer.Write();

        Assert.Equal("abc", Assert.Single(saved).AiSessionId);
    }

    [Fact]
    public async Task Write_ThatFails_IsReportedAndMadeUpForByTheNext()
    {
        Saving(_ => throw new IOException("full"));
        writer.Update(current => current with { AiSessionId = "abc" });
        await writer.Write();
        Assert.Contains("full", Assert.Single(reports), StringComparison.Ordinal);

        Saving(_ => Task.CompletedTask);
        await writer.Write();

        Assert.Equal("abc", Assert.Single(saved).AiSessionId);
    }

    [Fact]
    public async Task Request_DuringAWrite_EndsWithTheLastSettingsInOneMoreWrite()
    {
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Saving(_ =>
        {
            started.TrySetResult();
            return release.Task;
        });
        settings.Instructions = "0";
        writer.Request();
        await started.Task;

        for (int change = 1; change <= 5; change++)
        {
            settings.Instructions = $"{change}";
            writer.Request();
        }

        release.SetResult();
        await writer.Close();

        Assert.Equal(["0", "5"], saved.Select(link => link.Instructions));
    }

    [Fact]
    public async Task Request_ForASessionThatIsGone_DoesNotBringItBack()
    {
        store.Setup(mock => mock.Find(record.Id, It.IsAny<CancellationToken>())).ReturnsAsync((PromptSessionLink?)null);
        settings.Instructions = "changed";

        writer.Request();
        await writer.Close();

        Assert.Empty(saved);
    }

    [Fact]
    public async Task Replace_StoresTheRecordBeforeItCountsAndChangesWhatBelongsToItWithIt()
    {
        bool adopted = false;
        Saving(_ =>
        {
            Assert.Null(writer.Current.AiSessionId);
            return Task.CompletedTask;
        });

        await writer.Replace(record with { AiSessionId = "moved" }, () => adopted = true);

        Assert.True(adopted);
        Assert.Equal("moved", writer.Current.AiSessionId);
    }

    [Fact]
    public async Task Replace_ThatCannotBeStored_ChangesNothing()
    {
        Saving(_ => throw new IOException("full"));

        await Assert.ThrowsAsync<IOException>(() => writer.Replace(record with { AiSessionId = "moved" }, () => Assert.Fail("It was not stored.")));

        Assert.Null(writer.Current.AiSessionId);
    }

    [Fact]
    public async Task Replace_WhileATaskStarts_KeepsTheTaskAndStoresItWithTheNextWrite()
    {
        Saving(_ =>
        {
            writer.Update(current => current with { Tasks = [Running("task-1")] });
            return Task.CompletedTask;
        });
        await writer.Replace(record with { AiSessionId = "moved" });
        Saving(_ => Task.CompletedTask);

        await writer.Write();

        Assert.Empty(saved.First().Tasks);
        Assert.Equal("task-1", Assert.Single(saved.Last().Tasks).Id);
        Assert.Equal("moved", saved.Last().AiSessionId);
    }

    [Fact]
    public async Task ASettingChangedDuringReplace_IsStoredByTheWriteRequestedForIt()
    {
        Saving(_ =>
        {
            settings.Instructions = "changed";
            writer.Request();
            return Task.CompletedTask;
        });
        await writer.Replace(record with { AiSessionId = "moved" });
        Saving(_ => Task.CompletedTask);

        await writer.Close();

        Assert.Equal(("moved", "changed"), (saved.Last().AiSessionId, saved.Last().Instructions));
    }

    [Fact]
    public async Task Close_StoresWhatIsLeftAndTakesNoMoreRequests()
    {
        settings.Instructions = "last";

        await writer.Close();
        settings.Instructions = "too late";
        writer.Request();
        await Task.Delay(50);

        Assert.Equal("last", Assert.Single(saved).Instructions);
    }
}
