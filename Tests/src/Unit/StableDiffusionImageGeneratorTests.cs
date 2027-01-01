namespace Markwardt.LiveAi.Tests.Unit;

public sealed class StableDiffusionImageGeneratorTests
{
    private readonly List<HttpRequestMessage> sent = [];

    private readonly List<JsonElement> bodies = [];

    private Func<HttpRequestMessage, HttpResponseMessage> answer = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

    private IPromptImageGenerator Generator(PromptImageModels? models = null, int width = 1024, int height = 1024, string? guide = null)
        => new StableDiffusionImageGenerator(new Uri("http://localhost:7860"), models ?? PromptImageModels.All("default.safetensors"), width, height, [6, 20, 40], 3.5, guide, new HttpClient(new Answering(request =>
        {
            sent.Add(request);
            bodies.Add(JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.Clone());
            return answer(request);
        })));

    private HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private string Answer(int images = 1, string? seeds = "[11,12]")
        => $$"""{"images":[{{string.Join(',', Enumerable.Range(0, images).Select(_ => $"\"{Convert.ToBase64String(FakeImageGenerator.Png)}\""))}}],"info":{{(seeds is null ? "\"\"" : JsonSerializer.Serialize($$"""{"all_seeds":{{seeds}}}"""))}}}""";

    [Fact]
    public async Task Generate_PostsTheRequestToTheTxt2ImgEndpointAndReturnsTheImagesWithTheirSeeds()
    {
        answer = _ => Json(Answer(2));

        IReadOnlyList<PromptImageResult> images = await Generator().Generate(new PromptImageRequest { Prompt = "a red fox", Count = 2, NegativePrompt = "blurry", Seed = 5, Quality = PromptImageQuality.Draft, Width = 768, Height = 512 });

        Assert.Equal(("http://localhost:7860/sdapi/v1/txt2img", HttpMethod.Post), (sent.Single().RequestUri!.ToString(), sent.Single().Method));
        JsonElement body = bodies.Single();
        Assert.Equal(("a red fox", "blurry", 6, 768, 512, 2, 5), (body.GetProperty("prompt").GetString(), body.GetProperty("negative_prompt").GetString(), body.GetProperty("steps").GetInt32(), body.GetProperty("width").GetInt32(), body.GetProperty("height").GetInt32(), body.GetProperty("batch_size").GetInt32(), body.GetProperty("seed").GetInt64()));
        Assert.Equal((3.5, true, false), (body.GetProperty("cfg_scale").GetDouble(), body.GetProperty("send_images").GetBoolean(), body.GetProperty("save_images").GetBoolean()));
        Assert.Equal([11L, 12L], images.Select(image => image.Seed));
        Assert.All(images, image => Assert.Equal(FakeImageGenerator.Png, image.Content.ToArray()));
    }

    [Theory]
    [InlineData((int)PromptImageQuality.Draft, 6)]
    [InlineData((int)PromptImageQuality.Standard, 20)]
    [InlineData((int)PromptImageQuality.High, 40)]
    public async Task Generate_TurnsTheQualityIntoTheStepsItWasGiven(int quality, int steps)
    {
        answer = _ => Json(Answer());

        await Generator().Generate(new PromptImageRequest { Prompt = "x", Quality = (PromptImageQuality)quality });

        Assert.Equal(steps, bodies.Single().GetProperty("steps").GetInt32());
    }

    [Fact]
    public async Task Generate_UsesTheSizeItWasGivenWhenNoneIsAskedForAndARandomSeedAndNoNegativePrompt()
    {
        answer = _ => Json(Answer(1, null));

        IReadOnlyList<PromptImageResult> images = await Generator(width: 512, height: 768).Generate(new PromptImageRequest { Prompt = "x" });

        JsonElement body = bodies.Single();
        Assert.Equal((512, 768, -1L), (body.GetProperty("width").GetInt32(), body.GetProperty("height").GetInt32(), body.GetProperty("seed").GetInt64()));
        Assert.False(body.TryGetProperty("negative_prompt", out _));
        Assert.Null(Assert.Single(images).Seed);
    }

    [Theory]
    [InlineData(1000, 1000)]
    [InlineData(1, 64)]
    [InlineData(4096, 2048)]
    [InlineData(515, 512)]
    public async Task Generate_RoundsTheSizeToAMultipleOfEightWithinWhatTheServerTakes(int asked, int sent)
    {
        answer = _ => Json(Answer());

        await Generator().Generate(new PromptImageRequest { Prompt = "x", Width = asked, Height = asked });

        Assert.Equal((sent, sent), (bodies.Single().GetProperty("width").GetInt32(), bodies.Single().GetProperty("height").GetInt32()));
    }

    [Fact]
    public async Task Generate_LoadsTheCheckpointItWasGivenForTheImage()
    {
        answer = _ => Json(Answer());

        await Generator(PromptImageModels.All("sdxl_turbo.safetensors")).Generate(new PromptImageRequest { Prompt = "x" });

        Assert.Equal(("sdxl_turbo.safetensors", false), (bodies.Single().GetProperty("override_settings").GetProperty("sd_model_checkpoint").GetString(), bodies.Single().GetProperty("override_settings_restore_afterwards").GetBoolean()));
    }

    [Fact]
    public async Task Generate_LimitsTheCountToFour()
    {
        answer = _ => Json(Answer());

        await Generator().Generate(new PromptImageRequest { Prompt = "x", Count = 50 });

        Assert.Equal(4, bodies.Single().GetProperty("batch_size").GetInt32());
    }

    [Theory]
    [InlineData("""{"error":"OutOfMemoryError","detail":"CUDA out of memory"}""", "OutOfMemoryError")]
    [InlineData("""{"detail":"Not Found"}""", "Not Found")]
    [InlineData("nothing useful", "500")]
    public async Task Generate_ReportsWhatTheServerSaysWentWrong(string body, string expected)
    {
        answer = _ => Json(body, HttpStatusCode.InternalServerError);

        PromptException exception = await PromptAssert.Fails(PromptFailureKind.Unknown, () => Generator().Generate(new PromptImageRequest { Prompt = "x" }));

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"images":[]}""")]
    [InlineData("""{"other":1}""")]
    public async Task Generate_ReportsAnAnswerWithoutAnImage(string body)
    {
        answer = _ => Json(body);

        PromptException exception = await PromptAssert.Fails(PromptFailureKind.Unknown, () => Generator().Generate(new PromptImageRequest { Prompt = "x" }));

        Assert.Contains("without any image", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Generate_SaysToStartTheServerWithItsApiWhenItCannotBeReached()
    {
        answer = _ => throw new HttpRequestException("refused");

        PromptException exception = await PromptAssert.Fails(PromptFailureKind.Connection, () => Generator().Generate(new PromptImageRequest { Prompt = "x" }));

        Assert.Contains("http://localhost:7860", exception.Message, StringComparison.Ordinal);
        Assert.Contains("API turned on", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PromptImageCapability.Fast, "fast.safetensors")]
    [InlineData(PromptImageCapability.Strong, "strong.safetensors")]
    public async Task Generate_LoadsTheCheckpointOfTheCapabilityTheRequestAsksFor(PromptImageCapability capability, string checkpoint)
    {
        answer = _ => Json(Answer());
        PromptImageModels models = new() { Fast = "fast.safetensors", Strong = "strong.safetensors" };

        await Generator(models).Generate(new PromptImageRequest { Prompt = "x", Capability = capability });

        Assert.Equal(checkpoint, bodies.Single().GetProperty("override_settings").GetProperty("sd_model_checkpoint").GetString());
    }

    [Fact]
    public async Task Generate_WithoutACapability_LoadsTheFastCheckpoint()
    {
        answer = _ => Json(Answer());

        await Generator(new PromptImageModels { Fast = "a", Strong = "b" }).Generate(new PromptImageRequest { Prompt = "x" });

        Assert.Equal("a", bodies.Single().GetProperty("override_settings").GetProperty("sd_model_checkpoint").GetString());
    }

    [Fact]
    public void Features_OfferTheCapabilityOnlyWhenTheCheckpointsDiffer()
    {
        Assert.False(Generator(PromptImageModels.All("one")).Features.HasFlag(PromptImageFeatures.Capability));
        Assert.True(Generator(new PromptImageModels { Fast = "a", Strong = "b" }).Features.HasFlag(PromptImageFeatures.Capability));
    }

    [Fact]
    public async Task Generate_WithAnImage_RepaintsItAtItsOwnSizeOnTheImageToImageEndpoint()
    {
        answer = _ => Json(Answer());
        byte[] original = TestImages.Png(640, 480);

        await Generator().Generate(new PromptImageRequest { Prompt = "a fox at night", Images = [original] });

        JsonElement body = bodies.Single();
        Assert.Equal("http://localhost:7860/sdapi/v1/img2img", sent.Single().RequestUri!.ToString());
        Assert.Equal((Convert.ToBase64String(original), 0.75, 640, 480), (body.GetProperty("init_images")[0].GetString(), body.GetProperty("denoising_strength").GetDouble(), body.GetProperty("width").GetInt32(), body.GetProperty("height").GetInt32()));
        Assert.False(body.TryGetProperty("mask", out _));
    }

    [Fact]
    public async Task Generate_WithAMaskAStrengthAndASize_SendsThem()
    {
        answer = _ => Json(Answer());
        byte[] mask = TestImages.Png(640, 480);

        await Generator().Generate(new PromptImageRequest { Prompt = "x", Images = [TestImages.Png(640, 480)], Mask = mask, Strength = 0.3, Width = 512, Height = 512 });

        JsonElement body = bodies.Single();
        Assert.Equal((Convert.ToBase64String(mask), 0.3, 512, 512), (body.GetProperty("mask").GetString(), body.GetProperty("denoising_strength").GetDouble(), body.GetProperty("width").GetInt32(), body.GetProperty("height").GetInt32()));
    }

    [Fact]
    public async Task Generate_WithAnImageLargerThanWhatIsMade_KeepsItsShape()
    {
        answer = _ => Json(Answer());

        await Generator().Generate(new PromptImageRequest { Prompt = "x", Images = [TestImages.Png(4096, 2048)] });

        Assert.Equal((2048, 1024), (bodies.Single().GetProperty("width").GetInt32(), bodies.Single().GetProperty("height").GetInt32()));
    }

    [Fact]
    public async Task Generate_WithSeveralImages_Refuses()
    {
        await PromptAssert.Fails(PromptFailureKind.Unsupported, () => Generator().Generate(new PromptImageRequest { Prompt = "x", Images = [TestImages.Png(8, 8), TestImages.Png(8, 8)] }));

        Assert.Empty(sent);
    }

    [Fact]
    public async Task Generate_WhenTheServerHasNoImageToImageEndpoint_SaysSo()
    {
        PromptException exception = await PromptAssert.Fails(PromptFailureKind.Unsupported, () => Generator().Generate(new PromptImageRequest { Prompt = "x", Images = [TestImages.Png(8, 8)] }));

        Assert.Contains("/sdapi/v1/img2img", exception.Message, StringComparison.Ordinal);
    }
}
