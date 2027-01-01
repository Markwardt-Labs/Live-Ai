namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class CodexHomeTests : IDisposable
{
    private readonly TempFolder temp = new();

    public void Dispose()
        => temp.Dispose();

    private string Own(string name)
        => Path.Combine(temp.Path, "liveai", name);

    // As a system that refuses symbolic links to files, but not the ones to folders, for which there are junctions there.
    private CodexHome Copying()
    {
        Mock<ILinkMaker> linker = new();
        linker.Setup(mock => mock.Copies).Returns(true);
        linker.Setup(mock => mock.LinkFile(It.IsAny<string>(), It.IsAny<string>())).Callback((string link, string target) => new LinkMaker(false).LinkFile(link, target));
        linker.Setup(mock => mock.LinkFolder(It.IsAny<string>(), It.IsAny<string>())).Callback((string link, string target) => new LinkMaker().LinkFolder(link, target));
        return new CodexHome(linker.Object);
    }

    [Fact]
    public void Prepare_WithCopies_TakesTheNewerSignInEitherWayAndNoneAfterASignOut()
    {
        string user = temp.Combine("auth.json");
        File.WriteAllText(user, "first");
        CodexHome homes = Copying();

        homes.Prepare(temp.Path);
        Assert.Equal("first", File.ReadAllText(Own("auth.json")));
        Assert.Null(new FileInfo(Own("auth.json")).LinkTarget);

        File.WriteAllText(Own("auth.json"), "renewed");
        File.SetLastWriteTimeUtc(Own("auth.json"), DateTime.UtcNow.AddMinutes(1));
        homes.Prepare(temp.Path);
        Assert.Equal("renewed", File.ReadAllText(user));

        File.WriteAllText(user, "again");
        File.SetLastWriteTimeUtc(user, DateTime.UtcNow.AddMinutes(2));
        homes.Prepare(temp.Path);
        Assert.Equal("again", File.ReadAllText(Own("auth.json")));

        File.Delete(user);
        homes.Prepare(temp.Path);
        Assert.False(File.Exists(Own("auth.json")));
    }

    [Fact]
    public void Prepare_WithLinks_KeepsTheListOfModelsCodexStoredItself()
    {
        CodexHome homes = new();
        homes.Prepare(temp.Path);
        File.WriteAllText(Own("models_cache.json"), "{}");

        homes.Prepare(temp.Path);

        Assert.True(File.Exists(Own("models_cache.json")));
        Assert.Equal(temp.Combine("sessions"), new FileInfo(Own("sessions")).LinkTarget);
    }

    [Fact]
    public async Task WriteCatalog_WhileCodexDoesNotAnswer_CanBeCancelled()
    {
        CodexEngine engine = new(temp.Script("codex", "sleep 30"), temp.Path);
        using CancellationTokenSource cancellation = new(TimeSpan.FromMilliseconds(300));
        Stopwatch watch = Stopwatch.StartNew();

        Task preparing = engine.Prepare(new PromptEngineStart { WorkingFolder = temp.Path, Instructions = string.Empty }, cancellation.Token);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => preparing);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8));
    }

    [Fact]
    public async Task Prepare_BySeveralAtOnce_GivesAllOfThemTheFolder()
    {
        for (int round = 0; round < 100; round++)
        {
            string user = Directory.CreateDirectory(temp.Combine($"user{round}")).FullName;
            File.WriteAllText(Path.Combine(user, "auth.json"), "signed in");

            string[] made = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => new CodexHome().Prepare(user))));

            Assert.Equal("signed in", File.ReadAllText(Path.Combine(made[0], "auth.json")));
            Assert.NotNull(new FileInfo(Path.Combine(made[0], "sessions")).LinkTarget);
        }
    }
}
