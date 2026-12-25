namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class ModelChoiceSessionTests : IDisposable
{
    private readonly TempFolder temp = new();

    public void Dispose()
        => temp.Dispose();

    private ScriptEngine Engine(string resolved)
        => new(temp.Script("tool", "cat > /dev/null\necho 'SESSION one'\necho 'REPLY hi'\necho 'DONE'"))
        {
            Models =
            [
                new PromptModel { Id = "opus", ResolvedId = resolved, Settings = [PromptModelSetting.Choose("effort", "Effort", ["low", "high"])] },
                new PromptModel { Id = "claude-opus-5", Settings = [] }
            ]
        };

    private async Task<IReadOnlyList<string>> Ask(IPromptSession session)
    {
        Recorder<PromptEvent> recorder = new();
        using IDisposable subscription = session.Subscribe(recorder);
        await session.Request("hello");
        await recorder.Until(values => values.OfType<PromptStateEvent>().Any(change => change.State == PromptSessionState.Waiting));
        return [.. recorder.Values.OfType<PromptNoticeEvent>().Where(notice => notice.IsModelChange).Select(notice => notice.Text)];
    }

    [Fact]
    public async Task ASessionSaysWhenTheLatestVersionOfItsModelMovedSinceItLastRan()
    {
        ScriptEngine before = Engine("claude-opus-5-6");
        IPromptSession first = temp.Track(await TestServices.Make(before, temp.Combine("data")).Create(TestModels.Options));
        first.Configuration.Model = PromptModelTarget.Named("opus");
        first.Configuration.Effort = PromptEffortTarget.Named("max");
        Assert.Empty(await Ask(first));
        await first.DisposeAsync();

        ScriptEngine after = Engine("claude-opus-5-7");
        await using IPromptSession loaded = temp.Track(await TestServices.Make(after, temp.Combine("data")).Load(first.Id));

        Assert.Equal(("opus", "max"), (loaded.Configuration.Model.Name, loaded.Configuration.Effort.Level));
        Assert.Equal(["Opus now runs version 5.7, up from 5.6."], await Ask(loaded));
        Assert.Equal(("opus", "high"), (after.Starts[^1].Model, after.Starts[^1].Settings["effort"]));
        Assert.Empty(await Ask(loaded));
    }

    [Fact]
    public async Task ASessionPinnedToAVersionRunsItAndSaysWhenItIsGone()
    {
        ScriptEngine engine = Engine("claude-opus-5-6");
        await using IPromptSession session = temp.Track(await TestServices.Make(engine, temp.Combine("data")).Create(TestModels.Options));
        session.Configuration.Model = PromptModelTarget.Named("opus", "5");

        Assert.Empty(await Ask(session));
        Assert.Equal("claude-opus-5", engine.Starts[^1].Model);

        session.Configuration.Model = PromptModelTarget.Named("opus", "1");

        Assert.Equal(["Opus 1 is not offered any more, so the latest Opus (5.6) is used."], await Ask(session));
        Assert.Equal("opus", engine.Starts[^1].Model);
    }
}
