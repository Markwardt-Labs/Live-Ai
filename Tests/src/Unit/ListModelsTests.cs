namespace Markwardt.LiveAi.Tests.Unit;

public sealed class ListModelsTests
{
    private async Task<IReadOnlyList<string>> Models(string server, CancellationToken cancellation = default)
        => [.. (await new Prompter().ListModels(new LocalSetup { Server = new Uri(server) }, cancellation)).Models.Select(model => model.Name)];

    [Fact]
    public async Task Ollama_GivesTheNamesOfTheModelsThatCanCallTools()
    {
        using FakeModelServer server = new FakeModelServer().Answer("/api/tags", """
            { "models": [
                { "name": "gemma4:26b", "capabilities": ["completion", "vision", "tools"] },
                { "name": "nomic-embed-text:latest", "capabilities": ["embedding"] },
                { "name": "qwen3:8b", "capabilities": ["completion", "tools"] }
            ] }
            """);

        IReadOnlyList<string> models = await Models(server.Api);

        Assert.Equal(["gemma4:26b", "qwen3:8b"], models);
    }

    [Fact]
    public async Task Ollama_LeavesOutTheModelsThatWereMadeToGiveAModelAContextSize()
    {
        using FakeModelServer server = new FakeModelServer().Answer("/api/tags", """
            { "models": [
                { "name": "gemma4:26b", "capabilities": ["completion", "tools"] },
                { "name": "gemma4:26b-liveai-ctx8192", "capabilities": ["completion", "tools"] },
                { "name": "llama3:liveai-ctx4096", "capabilities": ["completion", "tools"] }
            ] }
            """);

        IReadOnlyList<string> models = await Models(server.Api);

        Assert.Equal(["gemma4:26b"], models);
    }

    [Fact]
    public async Task AModelServerThatDoesNotAnswer_IsAFailureAndNotAnEmptyList()
    {
        using FakeModelServer server = new();

        PromptException unreachable = await PromptAssert.Fails(PromptFailureKind.Connection, () => Models("http://127.0.0.1:1/v1"));
        await PromptAssert.Fails(PromptFailureKind.Connection, () => Models(server.Api));

        Assert.Contains("http://127.0.0.1:1", unreachable.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AModelServerWithoutModels_GivesAnEmptyListThatIsItsOwn()
    {
        using FakeModelServer server = new FakeModelServer().Answer("/api/tags", """{ "models": [] }""");

        PromptModelList list = await new Prompter().ListModels(new LocalSetup { Server = new Uri(server.Api) });

        Assert.Empty(list.Models);
        Assert.True(list.IsFromTool);
    }

    [Fact]
    public async Task AnImageServerThatCannotBeReached_IsAConnectionFailureAndAnOwnGeneratorHasNoList()
    {
        await PromptAssert.Fails(PromptFailureKind.Connection, () => new Prompter().ListModels(new LocalImageSetup { Server = new Uri("http://127.0.0.1:1") }));
        await PromptAssert.Fails(PromptFailureKind.Unsupported, () => new Prompter().ListModels(new CustomImageSetup { Generator = new FakeImageGenerator() }));
        await Assert.ThrowsAsync<ArgumentNullException>(() => new Prompter().ListModels((PromptImageSetup)null!));
    }

    [Fact]
    public async Task Ollama_StopsWhenTheCallerCancels()
    {
        using FakeModelServer server = new();
        using CancellationTokenSource cancellation = new();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Models(server.Api, cancellation.Token));
    }

    [Fact]
    public async Task Ollama_NamesAreAcceptedByTheModelMapping()
    {
        using FakeModelServer server = new FakeModelServer().Answer("/api/tags", """{ "models": [{ "name": "gemma4:26b", "capabilities": ["tools"] }] }""");

        string name = Assert.Single(await Models(server.Api));

        PromptCapabilityModels models = PromptCapabilityModels.All(name);
        Assert.Equal("gemma4:26b", models.For(PromptCapability.Max));
    }

    [Fact]
    public async Task StableDiffusion_GivesTheTitlesOfTheCheckpoints()
    {
        using FakeModelServer server = new FakeModelServer().Answer("/sdapi/v1/sd-models", """
            [
              {"title":"v1-5-pruned.safetensors [6ce0161689]","model_name":"v1-5-pruned","hash":"6ce0161689"},
              {"title":"animePastel.safetensors [aa11bb22cc]","model_name":"animePastel","hash":"aa11bb22cc"}
            ]
            """);

        IReadOnlyList<string> models = await new Prompter().ListModels(new LocalImageSetup { Server = new Uri(server.Root) });

        Assert.Equal(["animePastel.safetensors [aa11bb22cc]", "v1-5-pruned.safetensors [6ce0161689]"], models.Order());
    }

    [Fact]
    public async Task StableDiffusion_ExplainsWhenTheServerCannotBeAsked()
    {
        using FakeModelServer server = new();

        PromptException exception = await PromptAssert.Fails(PromptFailureKind.InvalidRequest, () => new Prompter().ListModels(new LocalImageSetup { Server = new Uri(server.Root) }));

        Assert.False(string.IsNullOrWhiteSpace(exception.Message));
    }

    [Fact]
    public async Task StableDiffusion_TitlesAreAcceptedByTheCheckpointMapping()
    {
        using FakeModelServer server = new FakeModelServer().Answer("/sdapi/v1/sd-models", """[{"title":"sd_turbo","model_name":"sd_turbo"}]""");

        string title = Assert.Single(await new Prompter().ListModels(new LocalImageSetup { Server = new Uri(server.Root) }));

        new LocalImageSetup { Models = PromptCapabilityModels.All(title) }.Validate();
    }
}
