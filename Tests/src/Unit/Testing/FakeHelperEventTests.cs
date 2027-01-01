namespace Markwardt.LiveAi.Tests.Unit;

public sealed class FakeHelperEventTests
{
    [Fact]
    public async Task AHelpersRunIsPlayedAndCountsInTheTotalsOfTheSessionOnly()
    {
        FakePromptSession session = new();
        PromptUsage used = new() { InputTokens = 7, OutputTokens = 3 };
        session.Reply(new PromptHelperEvent { Id = "run", Helper = "other", Provider = PromptProvider.Codex, Happened = new PromptUsageEvent { Usage = used } }, new PromptMessageEvent { Text = "done" });

        IPromptWork work = session.Start("go");
        PromptResult result = await work.Result;

        PromptHelperEvent told = Assert.Single(await work.Events().OfType<PromptHelperEvent>().ToListAsync());
        Assert.Equal((work.Id, work.Id), (told.Work, told.Happened.Work));
        Assert.Equal(used, session.Usage);
        Assert.Equal(new PromptUsage(), result.Usage);
    }

    [Fact]
    public async Task AFakeSessionStoresTheEditingSwitchAndNotTheImageSetup()
    {
        FakePrompter prompter = new();
        IPromptSession session = await prompter.Create(new ClaudeSetup(), new PromptSessionOptions { IsImageEditingAllowed = true, ImageGeneration = new OpenAiImageSetup { ApiKey = "key" } });
        ((FakePromptSession)session).Reply("ok");
        await session.Request("go");
        await session.DisposeAsync();

        IPromptSession loaded = await prompter.Load(session.Id);

        Assert.True(loaded.Configuration.IsImageEditingAllowed);
        Assert.Null(loaded.Transient.ImageGeneration);
    }
}
