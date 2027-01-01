namespace Markwardt.LiveAi.Tests.Unit;

public sealed class OpenAiCapabilityImageGeneratorTests
{
    private readonly List<HttpRequestMessage> sent = [];

    private readonly List<string> models = [];

    private readonly List<JsonElement> bodies = [];

    private Func<HttpRequestMessage, HttpResponseMessage> list;

    public OpenAiCapabilityImageGeneratorTests()
        => list = _ => Json("""{"data":[]}""");

    private OpenAiCapabilityImageGenerator Generator(PromptImageModels? named = null, string address = "https://api.openai.com/v1")
        => new("sk-test", named, new Uri(address), new Answering(request =>
        {
            sent.Add(request);

            if (request.Method == HttpMethod.Get)
            {
                return list(request);
            }

            JsonElement body = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.Clone();
            bodies.Add(body);
            models.Add(body.GetProperty("model").GetString()!);
            return Json($$"""{"data":[{"b64_json":"{{Convert.ToBase64String(FakeImageGenerator.Png)}}"}]}""");
        }));

    private HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public void TheGenerator_OffersTransparencyACapabilityChoiceAndEditing()
        => Assert.Equal(PromptImageFeatures.Transparency | PromptImageFeatures.Capability | PromptImageFeatures.Editing | PromptImageFeatures.Mask | PromptImageFeatures.References, Generator().Features);

    [Theory]
    [InlineData(PromptImageCapability.Fast, "gpt-image-2.6-flare")]
    [InlineData(PromptImageCapability.Strong, "gpt-image-2.6-sunburst")]
    public async Task Generate_WhenTheModelsCannotBeListed_UsesTheModelKnownForTheCapability(PromptImageCapability capability, string expected)
    {
        list = _ => Json("""{"error":{"message":"nope"}}""", HttpStatusCode.InternalServerError);

        await Generator().Generate(new PromptImageRequest { Prompt = "x", Capability = capability });

        Assert.Equal([expected], models);
    }

    [Theory]
    [InlineData(PromptImageCapability.Fast, "gpt-image-3-flare")]
    [InlineData(PromptImageCapability.Strong, "gpt-image-3-sunburst")]
    public async Task Generate_TakesTheNewestListedModelOfTheKindTheCapabilityMeans(PromptImageCapability capability, string expected)
    {
        list = _ => Json("""{"data":[{"id":"gpt-image-2.6-flare","created":100},{"id":"gpt-image-3-flare","created":300},{"id":"gpt-image-3-mini","created":400},{"id":"gpt-image-3-sunburst","created":300},{"id":"gpt-image-2","created":900}]}""");

        await Generator().Generate(new PromptImageRequest { Prompt = "x", Capability = capability });

        Assert.Equal([expected], models);
    }

    [Fact]
    public async Task Generate_ListsTheModelsOnceAndKeepsTheChoice()
    {
        list = _ => Json("""{"data":[{"id":"gpt-image-2.6-flare","created":100}]}""");
        OpenAiCapabilityImageGenerator generator = Generator();

        await generator.Generate(new PromptImageRequest { Prompt = "one" });
        await generator.Generate(new PromptImageRequest { Prompt = "two" });

        Assert.Single(sent, request => request.Method == HttpMethod.Get);
        Assert.Equal(["gpt-image-2.6-flare", "gpt-image-2.6-flare"], models);
    }

    [Fact]
    public async Task Generate_AfterAListingThatFailed_AsksAgain()
    {
        bool isListing = false;
        list = _ => isListing ? Json("""{"data":[{"id":"gpt-image-3-flare","created":300}]}""") : Json("""{"error":{"message":"nope"}}""", HttpStatusCode.InternalServerError);
        OpenAiCapabilityImageGenerator generator = Generator();

        await generator.Generate(new PromptImageRequest { Prompt = "one" });
        isListing = true;
        await generator.Generate(new PromptImageRequest { Prompt = "two" });
        await generator.Generate(new PromptImageRequest { Prompt = "three" });

        Assert.Equal(["gpt-image-2.6-flare", "gpt-image-3-flare", "gpt-image-3-flare"], models);
        Assert.Equal(2, sent.Count(request => request.Method == HttpMethod.Get));
    }

    [Theory]
    [InlineData(PromptImageCapability.Fast, "my-fast")]
    [InlineData(PromptImageCapability.Strong, "my-strong")]
    public async Task Generate_UsesANamedModelWithoutListing(PromptImageCapability capability, string expected)
    {
        await Generator(new PromptImageModels { Fast = "my-fast", Strong = "my-strong" }).Generate(new PromptImageRequest { Prompt = "x", Capability = capability });

        Assert.Equal([expected], models);
        Assert.DoesNotContain(sent, request => request.Method == HttpMethod.Get);
    }

    [Fact]
    public async Task Generate_WithOneNamedModel_ChoosesTheOther()
    {
        list = _ => Json("""{"data":[{"id":"gpt-image-3-flare","created":300}]}""");
        OpenAiCapabilityImageGenerator generator = Generator(new PromptImageModels { Strong = "my-strong" });

        await generator.Generate(new PromptImageRequest { Prompt = "x" });
        await generator.Generate(new PromptImageRequest { Prompt = "x", Capability = PromptImageCapability.Strong });

        Assert.Equal(["gpt-image-3-flare", "my-strong"], models);
    }

    [Theory]
    [InlineData("gpt-image-2", null, false)]
    [InlineData(null, "gpt-image-2-2026-04-21", false)]
    [InlineData("anything", "gpt-image-2.6-flare", true)]
    public void Features_OfferTransparencyOnlyWhenBothCapabilitiesHaveIt(string? fast, string? strong, bool expected)
        => Assert.Equal(expected, Generator(new PromptImageModels { Fast = fast, Strong = strong }).Features.HasFlag(PromptImageFeatures.Transparency));

    [Fact]
    public void Features_WithOneModelForBoth_OfferNoCapabilityChoice()
    {
        Assert.False(Generator(PromptImageModels.All("one")).Features.HasFlag(PromptImageFeatures.Capability));
        Assert.True(Generator(new PromptImageModels { Fast = "one" }).Features.HasFlag(PromptImageFeatures.Capability));
    }

    [Fact]
    public async Task Generate_SendsTheListingAndTheImagesTheKeyToTheAddress()
    {
        await Generator(address: "https://proxy.example/openai/v1/").Generate(new PromptImageRequest { Prompt = "x" });

        Assert.All(sent, request => Assert.Equal("Bearer sk-test", request.Headers.Authorization!.ToString()));
        Assert.Equal(["https://proxy.example/openai/v1/models", "https://proxy.example/openai/v1/images/generations"], sent.Select(request => request.RequestUri!.ToString()));
    }

    [Fact]
    public async Task Generate_WithImages_SendsThemAsDataToTheEditsEndpoint()
    {
        byte[] original = TestImages.Png(1024, 1024);

        await Generator(PromptImageModels.All("gpt-image-2.6-flare")).Generate(new PromptImageRequest { Prompt = "add a hat", Images = [original, FakeImageGenerator.Jpeg] });

        JsonElement body = bodies.Single();
        Assert.Equal("https://api.openai.com/v1/images/edits", sent.Single().RequestUri!.ToString());
        Assert.Equal([$"data:image/png;base64,{Convert.ToBase64String(original)}", $"data:image/jpeg;base64,{Convert.ToBase64String(FakeImageGenerator.Jpeg)}"], body.GetProperty("images").EnumerateArray().Select(image => image.GetProperty("image_url").GetString()));
        Assert.Equal("1024x1024", body.GetProperty("size").GetString());
        Assert.False(body.TryGetProperty("mask", out _));
    }

    [Fact]
    public async Task Generate_WithAMask_SendsIt()
    {
        byte[] mask = TestImages.Png(1024, 1024);

        await Generator(PromptImageModels.All("gpt-image-2.6-flare")).Generate(new PromptImageRequest { Prompt = "x", Images = [TestImages.Png(1024, 1024)], Mask = mask });

        Assert.Equal($"data:image/png;base64,{Convert.ToBase64String(mask)}", bodies.Single().GetProperty("mask").GetProperty("image_url").GetString());
    }

    [Theory]
    [InlineData("gpt-image-2.6-flare", 1920, 1080, null, "1920x1088")]
    [InlineData("gpt-image-2.6-flare", 400, 300, null, "auto")]
    [InlineData("gpt-image-1.5", 1920, 1080, null, "auto")]
    [InlineData("gpt-image-2.6-flare", 1920, 1080, 1024, "1024x1024")]
    public async Task Generate_EditingKeepsTheSizeOfTheOriginalUnlessOneIsAskedFor(string model, int width, int height, int? asked, string expected)
    {
        await Generator(PromptImageModels.All(model)).Generate(new PromptImageRequest { Prompt = "x", Images = [TestImages.Png(width, height)], Width = asked, Height = asked });

        Assert.Equal(expected, bodies.Single().GetProperty("size").GetString());
    }

    [Fact]
    public async Task Generate_WithMoreThanSixteenImages_Refuses()
        => await PromptAssert.Fails(PromptFailureKind.InvalidRequest, () => Generator(PromptImageModels.All("m")).Generate(new PromptImageRequest { Prompt = "x", Images = [.. Enumerable.Repeat((ReadOnlyMemory<byte>)FakeImageGenerator.Png, 17)] }));

    [Fact]
    public async Task AWrappingGenerator_ForcesTheCapabilityAndLeavesTheAiNoChoice()
    {
        IPromptImageGenerator wrapper = new Forcing(Generator(new PromptImageModels { Fast = "a", Strong = "b" }), PromptImageCapability.Strong);

        await wrapper.Generate(new PromptImageRequest { Prompt = "x" });

        Assert.Equal(["b"], models);
        Assert.False(wrapper.Features.HasFlag(PromptImageFeatures.Capability));
    }

    private sealed class Forcing(IPromptImageGenerator inner, PromptImageCapability capability) : IPromptImageGenerator
    {
        public PromptImageFeatures Features => inner.Features & ~PromptImageFeatures.Capability;

        public string? PromptGuide => inner.PromptGuide;

        public Task<IReadOnlyList<PromptImageResult>> Generate(PromptImageRequest request, CancellationToken cancellation = default)
            => inner.Generate(request with { Capability = capability }, cancellation);
    }
}
