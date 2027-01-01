namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PrompterTests
{
    private readonly Mock<IPromptSessionStore> store = new();

    private readonly Mock<IPromptSessionOpener> opener = new();

    private readonly Mock<ITurnRunner> runner = new();

    private readonly Mock<IPromptSession> session = new();

    private readonly List<PromptSetup> asked = [];

    private readonly List<string> folders = [];

    public PrompterTests()
    {
        store.Setup(mock => mock.GetWorkspaceFolder(It.IsAny<Guid>())).Returns((Guid id) => TestWorkspaces.Of(id));
        store.SetupGet(mock => mock.Locks).Returns(new PromptSessionLocks(null));
        store.Setup(mock => mock.List(It.IsAny<CancellationToken>())).ReturnsAsync(new PromptStoredSessions([], true));
        store.Setup(mock => mock.Save(It.IsAny<PromptSessionLink>(), It.IsAny<CancellationToken>())).Callback<PromptSessionLink, CancellationToken>((link, _) => folders.Add(link.WorkingFolder)).Returns(Task.CompletedTask);
        opener.Setup(mock => mock.Open(It.IsAny<PromptSessionLink>(), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), It.IsAny<string?>(), It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>())).Returns(session.Object);
    }

    private Prompter Subject(PromptProvider provider = PromptProvider.Claude)
        => new(store.Object, opener.Object, runner.Object, TimeProvider.System, options =>
        {
            asked.Add(options);
            Mock<IPromptEngine> engine = new();
            engine.SetupGet(mock => mock.Identifier).Returns(provider.ToString());
            engine.SetupGet(mock => mock.Provider).Returns(provider);
            engine.Setup(mock => mock.HasSession(It.IsAny<string>())).Returns(true);
            return engine.Object;
        });

    private void Clean()
    {
        foreach (string folder in folders.Where(folder => folder != AppContext.BaseDirectory))
        {
            Directory.Delete(folder);
        }
    }

    private PromptSessionLink Stored(PromptSetup? options, PromptProvider provider = PromptProvider.Claude, string? aiSessionId = "abc", bool imagesAllowed = false)
    {
        PromptSessionLink link = new() { LastLoaded = TestModels.Loaded, Id = Guid.NewGuid(), Provider = provider, WorkingFolder = AppContext.BaseDirectory, AiSessionId = aiSessionId, Setup = options, IsImageGenerationAllowed = imagesAllowed };
        store.Setup(mock => mock.Find(link.Id, It.IsAny<CancellationToken>())).ReturnsAsync(link);
        return link;
    }

    [Fact]
    public async Task LoadOrCreate_WhenTheSwitchFails_LeavesTheChosenTemporaryFolderAsItWas()
    {
        using TempFolder workspace = new();
        string chosen = Directory.CreateDirectory(workspace.Combine("chosen")).FullName;
        string left = Path.Combine(chosen, "left.txt");
        File.WriteAllText(Path.Combine(chosen, SessionTemp.MarkerName), "mark");
        File.WriteAllText(left, "x");
        PromptSessionLink link = Stored(new ClaudeSetup());
        PromptSessionOpener real = new(store.Object, runner.Object, Mock.Of<IPromptToolHost>(), new PromptLibraryTools());
        Prompter prompter = new(store.Object, real, runner.Object, TimeProvider.System, setup =>
        {
            Mock<IPromptEngine> engine = new();
            PromptProvider provider = setup is CodexSetup ? PromptProvider.Codex : PromptProvider.Claude;
            engine.SetupGet(mock => mock.Identifier).Returns(provider.ToString());
            engine.SetupGet(mock => mock.Provider).Returns(provider);
            engine.Setup(mock => mock.HasSession(It.IsAny<string>())).Returns(true);
            engine.Setup(mock => mock.Materialize(It.IsAny<PromptEngineStart>(), It.IsAny<CancellationToken>())).ThrowsAsync(new PromptException("no copy"));
            return engine.Object;
        });

        await Assert.ThrowsAsync<PromptException>(() => prompter.LoadOrCreate(link.Id.ToString("N"), new CodexSetup { ApiKey = "key" }, new PromptSessionOptions { TempFolder = chosen }));

        Assert.True(File.Exists(left));
    }

    [Fact]
    public async Task Create_WithOptionsTheSessionRefuses_ClosesIt()
    {
        using TempFolder workspace = new();
        session.Setup(mock => mock.Apply(It.IsAny<PromptSessionOptions>())).Throws(new ArgumentException("refused"));

        await Assert.ThrowsAnyAsync<Exception>(() => Subject().Create(new ClaudeSetup { WorkspacePath = workspace.Path }, new PromptSessionOptions { Instructions = "be brief" }));

        session.Verify(mock => mock.DisposeAsync(), Times.Once);
    }

    [Fact]
    public async Task Create_ByTheTypeOfTheSetup_StoresThemWithTheLinkAndOpensTheSessionWithTheKeyAndTheWorkspace()
    {
        using TempFolder workspace = new();
        ClaudeSetup options = new() { ApiKey = "key", WorkspacePath = workspace.Path };

        IPromptSession created = await Subject().Create(options);

        Assert.Same(session.Object, created);
        Assert.Equal([options], asked);
        store.Verify(mock => mock.Save(It.Is<PromptSessionLink>(link => link.Setup == options && link.Provider == PromptProvider.Claude && link.WorkspacePath == workspace.Path), It.IsAny<CancellationToken>()), Times.Once);
        opener.Verify(mock => mock.Open(It.IsAny<PromptSessionLink>(), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), "key", It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>()), Times.Once);
    }

    [Fact]
    public async Task Create_WithCodexAndLocalSetup_UsesTheirOwnWorkspaceAndKey()
    {
        using TempFolder workspace = new();
        Prompter prompter = Subject();

        await prompter.Create(new CodexSetup { ApiKey = "codex-key" });
        await prompter.Create(new LocalSetup { Models = PromptCapabilityModels.All("gemma4:26b"), WorkspacePath = workspace.Path });

        opener.Verify(mock => mock.Open(It.IsAny<PromptSessionLink>(), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), "codex-key", It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>()), Times.Once);
        opener.Verify(mock => mock.Open(It.Is<PromptSessionLink>(link => link.WorkspacePath == workspace.Path), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), null, It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>()), Times.Once);
        foreach (string folder in folders.Where(folder => folder != workspace.Path))
        {
            Directory.Delete(folder);
        }
    }

    [Fact]
    public async Task Create_WithSetupOfAKindTheLibraryDoesNotKnow_IsRefused()
    {
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => Subject().Create(new UnknownOptions()));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Subject().Create(null!));

        store.Verify(mock => mock.Save(It.IsAny<PromptSessionLink>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Create_ReusesTheEngineForTheSameToolAndMakesAnotherWhenTheEnvironmentOrTheSetupChangesIt()
    {
        Prompter prompter = Subject();

        await prompter.Create(new ClaudeSetup { ApiKey = "a" });
        await prompter.Create(new ClaudeSetup { ApiKey = "b" });
        prompter.Reconfigure(new PromptEnvironment { ClaudeCommand = "other-claude" });
        await prompter.Create(new ClaudeSetup());
        prompter.Reconfigure(new PromptEnvironment { ClaudeConfigFolder = "/config" });
        await prompter.Create(new ClaudeSetup());
        await prompter.Create(new LocalSetup { Model = "a" });
        await prompter.Create(new LocalSetup { Models = PromptCapabilityModels.All("a"), Server = LocalSetup.DefaultServer });
        await prompter.Create(new LocalSetup { Models = new PromptCapabilityModels { Fast = "a", Balanced = "a", Strong = "a", Max = "b" } });
        await prompter.Create(new LocalSetup { Model = "a", Contexts = PromptCapabilityContexts.All(4096) });
        await prompter.Create(new LocalSetup { Model = "a", Contexts = new PromptCapabilityContexts { Max = 4096 } });
        await prompter.Create(new LocalSetup { Model = "a", Server = new Uri("http://box:11434/v1") });

        Assert.Equal(8, asked.Count);
        foreach (string folder in folders)
        {
            Directory.Delete(folder);
        }
    }

    [Fact]
    public async Task Create_UsesTheKeyOfTheEnvironmentUnlessTheSetupHasItsOwnAndStoresOnlyThatItDid()
    {
        Prompter prompter = Subject();
        prompter.Reconfigure(new PromptEnvironment { ClaudeApiKey = "claude-env", CodexApiKey = "codex-env" });

        await prompter.Create(new ClaudeSetup());
        await prompter.Create(new ClaudeSetup { ApiKey = "own" });
        await prompter.Create(new CodexSetup());

        opener.Verify(mock => mock.Open(It.IsAny<PromptSessionLink>(), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), "claude-env", It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>()), Times.Once);
        opener.Verify(mock => mock.Open(It.IsAny<PromptSessionLink>(), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), "own", It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>()), Times.Once);
        opener.Verify(mock => mock.Open(It.IsAny<PromptSessionLink>(), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), "codex-env", It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>()), Times.Once);
        store.Verify(mock => mock.Save(It.Is<PromptSessionLink>(link => new ClaudeSetup().Equals(link.Setup) && link.FromEnvironment == PromptEnvironmentParts.ApiKey), It.IsAny<CancellationToken>()), Times.Once);
        store.Verify(mock => mock.Save(It.Is<PromptSessionLink>(link => new CodexSetup().Equals(link.Setup) && link.FromEnvironment == PromptEnvironmentParts.ApiKey), It.IsAny<CancellationToken>()), Times.Once);
        foreach (string folder in folders)
        {
            Directory.Delete(folder);
        }
    }

    [Fact]
    public async Task Load_UsesTheKeyTheSessionWasCreatedWithEvenWhenTheEnvironmentHasAnother()
    {
        Prompter prompter = Subject();
        prompter.Reconfigure(new PromptEnvironment { ClaudeApiKey = "claude-env" });
        PromptSessionLink withKey = Stored(new ClaudeSetup { ApiKey = "stored" });
        PromptSessionLink without = Stored(new ClaudeSetup());

        await prompter.Load(withKey.Id.ToString("N"));
        await prompter.Load(without.Id.ToString("N"));

        opener.Verify(mock => mock.Open(It.Is<PromptSessionLink>(opened => opened.Id == withKey.Id), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), "stored", It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>()), Times.Once);
        opener.Verify(mock => mock.Open(It.Is<PromptSessionLink>(opened => opened.Id == without.Id), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), null, It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>()), Times.Once);
    }

    [Fact]
    public async Task Test_UsesTheKeyOfTheEnvironmentWhenTheSetupHasNone()
    {
        Mock<IPromptEngine> engine = new();
        engine.SetupGet(mock => mock.Identifier).Returns("Claude Code");
        engine.Setup(mock => mock.CreateTestStart("claude-env", It.IsAny<CancellationToken>())).ReturnsAsync(new ProcessStartInfo("tool"));
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(Finished());
        Prompter prompter = new(store.Object, opener.Object, runner.Object, TimeProvider.System, _ => engine.Object, new PromptEnvironment { ClaudeApiKey = "claude-env" });

        PromptTestResult result = await prompter.Test(new ClaudeSetup());

        Assert.True(result.IsAvailable);
    }

    [Fact]
    public void Environment_StartsWithTheDefaultsOfTheToolsAndRefusesNull()
    {
        Prompter prompter = Subject();

        Assert.Equal(("claude", null, "codex", null, "opencode"), (prompter.Environment.ClaudeCommand, prompter.Environment.ClaudeConfigFolder, prompter.Environment.CodexCommand, prompter.Environment.CodexConfigFolder, prompter.Environment.LocalCommand));
        Assert.Null(prompter.Environment.ImageGeneration);
        Assert.Equal((null, null), (prompter.Environment.ClaudeApiKey, prompter.Environment.CodexApiKey));
        Assert.Throws<ArgumentNullException>(() => prompter.Reconfigure(null!));
    }

    [Fact]
    public async Task Create_StartsTheConfigurationOfTheSessionWithTheOptions()
    {
        Prompter prompter = Subject();

        await prompter.Create(new ClaudeSetup(), new PromptSessionOptions { Model = PromptCapability.Max, Effort = PromptEffort.Low, IsShellAllowed = true, IsSystemAccessAllowed = true, IsWebAllowed = true, Instructions = "Be brief.", IsImageGenerationAllowed = true });

        store.Verify(mock => mock.Save(It.Is<PromptSessionLink>(link => link.Capability == PromptCapability.Max && link.Effort == PromptEffort.Low && link.IsShellAllowed && link.IsSystemAccessAllowed && link.IsWebAllowed && link.Instructions == "Be brief." && link.IsImageGenerationAllowed), It.IsAny<CancellationToken>()), Times.Once);
        Clean();
    }

    [Fact]
    public async Task Create_UsesItsOwnOptionsAndLoadKeepsWhatTheSessionWasLeftWithUnlessItIsGivenSomethingElse()
    {
        Prompter prompter = Subject();
        await prompter.Create(new ClaudeSetup());
        await prompter.Create(new ClaudeSetup(), new PromptSessionOptions { Model = PromptCapability.Strong, IsSystemAccessAllowed = true });
        PromptSessionLink link = Stored(new ClaudeSetup());
        PromptSessionLink changed = Stored(new ClaudeSetup());

        await prompter.Load(link.Id.ToString("N"));
        await prompter.Load(changed.Id.ToString("N"), new PromptSessionOptions { Model = PromptCapability.Fast });

        store.Verify(mock => mock.Save(It.Is<PromptSessionLink>(saved => saved.Capability == PromptCapability.Balanced && !saved.IsSystemAccessAllowed && saved.WorkingFolder != AppContext.BaseDirectory), It.IsAny<CancellationToken>()), Times.Once);
        store.Verify(mock => mock.Save(It.Is<PromptSessionLink>(saved => saved.Capability == PromptCapability.Strong && saved.IsSystemAccessAllowed && saved.WorkingFolder != AppContext.BaseDirectory), It.IsAny<CancellationToken>()), Times.Once);
        store.Verify(mock => mock.Save(It.Is<PromptSessionLink>(saved => saved.Id == link.Id && saved.Capability == PromptCapability.Balanced && !saved.IsSystemAccessAllowed), It.IsAny<CancellationToken>()), Times.Once);
        store.Verify(mock => mock.Save(It.Is<PromptSessionLink>(saved => saved.Id == changed.Id && saved.Capability == PromptCapability.Fast), It.IsAny<CancellationToken>()), Times.Once);
        Clean();
    }

    [Fact]
    public async Task Create_RefusesOptionsThatAreNotAllowedAndStoresNothing()
    {
        PromptSessionOptions options = new() { Delegation = (PromptDelegation)99 };
        opener.Setup(mock => mock.Check(options, null)).Throws<ArgumentOutOfRangeException>();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Subject().Create(new ClaudeSetup(), options));

        store.Verify(mock => mock.Save(It.IsAny<PromptSessionLink>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Create_WithoutOptions_StartsWithTheUsualConfiguration()
    {
        await Subject().Create(new CodexSetup());

        store.Verify(mock => mock.Save(It.Is<PromptSessionLink>(link => link.Capability == PromptCapability.Balanced && link.Effort == PromptEffort.High && !link.IsShellAllowed && !link.IsSystemAccessAllowed && !link.IsWebAllowed && link.Instructions == null && !link.IsImageGenerationAllowed), It.IsAny<CancellationToken>()), Times.Once);
        foreach (string folder in folders)
        {
            Directory.Delete(folder);
        }
    }

    [Fact]
    public async Task AnImageSetupOfTheEnvironmentThatIsNotValid_OnlyRefusesTheSessionsThatAllowImageGeneration()
    {
        Prompter prompter = Subject();
        PromptImageSetup invalid = new OpenAiImageSetup { ApiKey = " " };
        prompter.Reconfigure(new PromptEnvironment { ImageGeneration = invalid });
        PromptSessionLink allowed = Stored(new ClaudeSetup(), imagesAllowed: true);
        PromptSessionLink notAllowed = Stored(new ClaudeSetup());

        await PromptAssert.Fails(PromptFailureKind.Configuration, () => prompter.Create(new ClaudeSetup(), new PromptSessionOptions { IsImageGenerationAllowed = true }));
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => prompter.Load(allowed.Id.ToString("N")));
        await prompter.Create(new ClaudeSetup());
        await prompter.Load(notAllowed.Id.ToString("N"));

        store.Verify(mock => mock.Save(It.Is<PromptSessionLink>(saved => saved.Id == allowed.Id), It.IsAny<CancellationToken>()), Times.Never);
        store.Verify(mock => mock.Save(It.Is<PromptSessionLink>(saved => saved.Id == notAllowed.Id), It.IsAny<CancellationToken>()), Times.Once);
        opener.Verify(mock => mock.Open(It.Is<PromptSessionLink>(opened => opened.Id == notAllowed.Id), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), null, It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>()), Times.Once);
        opener.Verify(mock => mock.Open(It.Is<PromptSessionLink>(opened => opened.Id == allowed.Id), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), It.IsAny<string?>(), It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>()), Times.Never);
        foreach (string folder in folders.Where(folder => folder != AppContext.BaseDirectory))
        {
            Directory.Delete(folder);
        }
    }

    [Fact]
    public async Task Load_ReadsTheSetupOfTheStoredSessionToPickTheToolAndTakesNoSetupOfItsOwn()
    {
        ClaudeSetup options = new() { ApiKey = "stored-key" };
        PromptSessionLink link = Stored(options);

        IPromptSession loaded = await Subject().Load(link.Id.ToString("N"));

        Assert.Same(session.Object, loaded);
        Assert.Equal([options], asked);
        opener.Verify(mock => mock.Open(It.Is<PromptSessionLink>(opened => opened.Id == link.Id), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), "stored-key", It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>()), Times.Once);
    }

    [Fact]
    public async Task Load_OfAnUnknownIdentifier_Throws()
    {
        await Assert.ThrowsAsync<PromptException>(() => Subject().Load(Guid.NewGuid().ToString("N")));
        await Assert.ThrowsAsync<PromptException>(() => Subject().Load("not a guid"));
    }

    [Fact]
    public async Task LoadAndDelete_OfASessionStoredWithoutSetup_Throw()
    {
        PromptSessionLink link = Stored(null);

        await Assert.ThrowsAsync<PromptException>(() => Subject().Load(link.Id.ToString("N")));
        await Assert.ThrowsAsync<PromptException>(() => Subject().Delete(link.Id.ToString("N")));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task ABlankKey_IsRefused(string key)
    {
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => Subject().Create(new ClaudeSetup { ApiKey = key }), "invalid_setup");
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => Subject(PromptProvider.Codex).Create(new CodexSetup { ApiKey = key }), "invalid_setup");
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => Subject(PromptProvider.Copilot).Create(new CopilotSetup { ApiKey = key }), "invalid_setup");
        store.Verify(mock => mock.Save(It.IsAny<PromptSessionLink>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task LocalWithoutAModelForACapability_IsRefusedWhereItIsUsed()
    {
        Prompter prompter = Subject(PromptProvider.Local);
        LocalSetup blank = new() { Models = new PromptCapabilityModels { Fast = "a", Balanced = " ", Strong = "c", Max = "d" } };
        LocalSetup missing = new();
        LocalSetup both = new() { Model = "a", Models = PromptCapabilityModels.All("a") };

        await PromptAssert.Fails(PromptFailureKind.Configuration, () => prompter.Create(blank));
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => prompter.Create(missing));
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => prompter.Create(both));
        Assert.Equal((false, "invalid_setup"), await Tested(prompter, blank));
        Assert.Equal((false, "invalid_setup"), await Tested(prompter, missing));
        store.Verify(mock => mock.Save(It.IsAny<PromptSessionLink>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Resolve_SaysWhatAGeneralAndANamedChoiceComeTo()
    {
        Prompter prompter = new(store.Object, opener.Object, runner.Object, TimeProvider.System, _ =>
        {
            Mock<IPromptEngine> engine = new();
            engine.SetupGet(mock => mock.Identifier).Returns("Claude");
            engine.SetupGet(mock => mock.Provider).Returns(PromptProvider.Claude);
            engine.Setup(mock => mock.GetModels(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(
            [
                new PromptModel { Id = "sonnet", Name = "Sonnet", Settings = [PromptModelSetting.Choose("effort", "Effort", ["low", "high"])] },
                new PromptModel { Id = "opus", Settings = [] }
            ]);
            return engine.Object;
        });

        PromptModelResolution byDefault = await prompter.Resolve(new ClaudeSetup());
        PromptModelResolution general = await prompter.Resolve(new ClaudeSetup(), PromptCapability.Strong, PromptEffort.High);
        PromptModelResolution named = await prompter.Resolve(new ClaudeSetup(), PromptModelTarget.Named("sonnet"), PromptEffortTarget.Named("max"));

        Assert.Equal(("sonnet", "Sonnet", "high"), (byDefault.ModelId, byDefault.Name, byDefault.EffortLevel));
        Assert.Equal(("opus", "opus", null), (general.ModelId, general.Name, general.EffortLevel));
        Assert.Equal(("sonnet", "high"), (named.ModelId, named.EffortLevel));
        store.Verify(mock => mock.Save(It.IsAny<PromptSessionLink>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ASetupThatLeavesTheModelOfACapabilityBlank_IsRefused()
    {
        ClaudeSetup blank = new() { Models = PromptCapabilityModels.All(" ") };

        await PromptAssert.Fails(PromptFailureKind.Configuration, () => Subject().Create(blank));
        await PromptAssert.Fails(PromptFailureKind.Configuration, () => Subject().Resolve(blank));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Subject().Resolve(null!));
    }

    [Fact]
    public async Task ALocalSessionStoredWithoutItsModel_CannotBeLoaded()
    {
        PromptSessionLink link = Stored(new LocalSetup(), PromptProvider.Local);

        PromptException refused = await PromptAssert.Fails(PromptFailureKind.Configuration, () => Subject(PromptProvider.Local).Load(link.Id.ToString("N")));

        Assert.Equal("missing_setup", refused.Failure.Code);
    }

    [Fact]
    public async Task Load_OfASessionStoredWithLocalSetupWhoseModelsNobodyNames_Throws_ButDeleteDoesNotNeedThem()
    {
        PromptSessionLink link = Stored(new LocalSetup(), PromptProvider.Local);

        await PromptAssert.Fails(PromptFailureKind.Configuration, () => Subject(PromptProvider.Local).Load(link.Id.ToString("N")));
        Assert.True(await Subject(PromptProvider.Local).Delete(link.Id.ToString("N")));
    }

    [Fact]
    public async Task Move_UsesTheStoredSetupToPickTheToolAndMovesTheStoredSessionWithoutLoadingIt()
    {
        using TempFolder target = new();
        PromptSessionLink link = Stored(new CodexSetup(), PromptProvider.Codex) with { WorkingFolder = "/gone", WorkspacePath = "/gone" };
        store.Setup(mock => mock.Find(link.Id, It.IsAny<CancellationToken>())).ReturnsAsync(link);

        await Subject(PromptProvider.Codex).Move(link.Id.ToString("N"), target.Path);

        store.Verify(mock => mock.Save(It.Is<PromptSessionLink>(saved => saved.Id == link.Id && saved.WorkspacePath == target.Path && saved.WorkingFolder == target.Path), It.IsAny<CancellationToken>()), Times.Once);
        opener.Verify(mock => mock.Open(It.IsAny<PromptSessionLink>(), It.IsAny<IPromptToolService>(), It.IsAny<IPromptEngine>(), It.IsAny<string?>(), It.IsAny<IPromptSessionLock?>(), It.IsAny<PromptEnvironment?>(), It.IsAny<PromptSessionFolders?>()), Times.Never);
        Assert.IsType<CodexSetup>(Assert.Single(asked));
    }

    [Fact]
    public async Task Move_OfASessionNobodyKnows_IsRefused()
    {
        await Assert.ThrowsAsync<PromptException>(() => Subject().Move(Guid.NewGuid().ToString("N"), AppContext.BaseDirectory));
        await Assert.ThrowsAsync<PromptException>(() => Subject().Move(Guid.NewGuid().ToString("N"), null));
    }

    [Fact]
    public async Task Delete_OfAnUnknownIdentifier_IsFalse()
    {
        Assert.False(await Subject().Delete(Guid.NewGuid().ToString("N")));
        Assert.False(await Subject().Delete("not a guid"));
    }

    [Fact]
    public async Task Delete_UsesTheStoredSetupToPickTheToolAndRemovesTheLink()
    {
        PromptSessionLink link = Stored(new CodexSetup(), PromptProvider.Codex);

        bool deleted = await Subject(PromptProvider.Codex).Delete(link.Id.ToString("N"));

        Assert.True(deleted);
        store.Verify(mock => mock.Delete(link.Id), Times.Once);
        Assert.IsType<CodexSetup>(Assert.Single(asked));
    }

    [Fact]
    public async Task List_DescribesTheSessionsOfEveryTool()
    {
        Guid claude = Guid.NewGuid();
        DateTimeOffset created = new(2026, 5, 1, 0, 0, 0, TimeSpan.Zero);
        store.Setup(mock => mock.List(It.IsAny<CancellationToken>())).ReturnsAsync(new PromptStoredSessions(
        [
            new PromptSessionLink { Id = claude, LastLoaded = created, Provider = PromptProvider.Claude, WorkingFolder = "/project", WorkspacePath = "/project", AiSessionId = "abc" },
            new PromptSessionLink { LastLoaded = TestModels.Loaded, Id = Guid.NewGuid(), Provider = PromptProvider.Codex, WorkingFolder = "/w" }
        ], true));

        IReadOnlyList<PromptSessionInfo> sessions = await Subject().List();

        Assert.Equal(new PromptSessionInfo { Id = claude.ToString("N"), Provider = PromptProvider.Claude, LastLoaded = created, LastUsed = created, WorkspacePath = "/project" }, sessions[0]);
        Assert.Equal([PromptProvider.Claude, PromptProvider.Codex], sessions.Select(info => info.Provider));
    }

    [Fact]
    public async Task Test_AsksTheToolOfTheSetupWithTheirKey()
    {
        Mock<IPromptEngine> engine = new();
        engine.SetupGet(mock => mock.Identifier).Returns("Claude Code");
        engine.Setup(mock => mock.CreateTestStart("key", It.IsAny<CancellationToken>())).ReturnsAsync(new ProcessStartInfo("tool"));
        runner.Setup(mock => mock.Run(engine.Object, It.IsAny<ProcessStartInfo>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(Finished());
        Prompter prompter = new(store.Object, opener.Object, runner.Object, TimeProvider.System, _ => engine.Object);

        PromptTestResult result = await prompter.Test(new ClaudeSetup { ApiKey = "key" });

        Assert.True(result.IsAvailable);
        Assert.Equal((false, "invalid_setup"), await Tested(prompter, new UnknownOptions()));
        await Assert.ThrowsAsync<ArgumentNullException>(() => prompter.Test(null!));
    }

    private async Task<(bool, string?)> Tested(Prompter prompter, PromptSetup setup)
    {
        PromptTestResult result = await prompter.Test(setup);
        return (result.IsAvailable, result.Failure?.Code);
    }

    private async IAsyncEnumerable<PromptEngineEvent> Finished()
    {
        await Task.Yield();
        yield return new PromptEngineEvent { Kind = PromptEngineEventKind.Finished };
    }

    private sealed record UnknownOptions : PromptSetup;
}
