namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptImageSetupTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_RefusesAnOpenAiKeyThatIsMissingOrBlank(string? key)
        => PromptAssert.Refuses(PromptFailureKind.Configuration, () => new OpenAiImageSetup { ApiKey = key! }.Validate());

    [Fact]
    public void Factory_MakesTheGeneratorOfAService_AndChecksTheSetup()
    {
        IPromptImageGenerator.Factory factory = new();

        Assert.True(factory.Create(new OpenAiImageSetup { ApiKey = "key" }).Features.HasFlag(PromptImageFeatures.Transparency));
        PromptAssert.Refuses(PromptFailureKind.Configuration, () => factory.Create(new OpenAiImageSetup { ApiKey = " " }));
    }

    [Fact]
    public void CustomSetup_GivesTheGeneratorOfTheApplication_AndHasNoJsonForm()
    {
        FakeImageGenerator own = new();
        PromptImageSetup setup = new CustomImageSetup { Generator = own };

        setup.Validate();

        Assert.Same(own, setup.CreateGenerator());
        PromptAssert.Refuses(PromptFailureKind.Configuration, () => new CustomImageSetup { Generator = null! }.Validate());
        Assert.Throws<NotSupportedException>(() => JsonSerializer.Serialize(setup));
    }

    [Fact]
    public void OpenAiSetupStoredWithoutAKey_CannotBeRead()
        => Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PromptImageSetup>("""{"service":"openai"}"""));

    [Fact]
    public void Validate_AcceptsAnOpenAiKey()
        => new OpenAiImageSetup { ApiKey = "key" }.Validate();

    [Fact]
    public void Validate_RefusesAMissingCheckpointMapping()
        => PromptAssert.Refuses(PromptFailureKind.Configuration, () => new LocalImageSetup { Models = null! }.Validate());

    [Fact]
    public void Validate_RefusesACheckpointMappingWithABlankTitle()
        => PromptAssert.Refuses(PromptFailureKind.Configuration, () => new LocalImageSetup { Models = new PromptImageModels { Fast = "a", Strong = " " } }.Validate());

    [Fact]
    public void Validate_RefusesAStableDiffusionServerThatIsMissing()
        => PromptAssert.Refuses(PromptFailureKind.Configuration, () => new LocalImageSetup { Server = null!, Models = PromptImageModels.All("a") }.Validate());

    [Fact]
    public void Validate_AcceptsAStableDiffusionServerWithACheckpoint()
        => new LocalImageSetup { Models = PromptImageModels.All("a") }.Validate();

    [Fact]
    public void Validate_RefusesAKindOfSetupTheLibraryDoesNotKnow()
        => PromptAssert.Refuses(PromptFailureKind.Configuration, () => new UnknownImageSetup().Validate());

    [Fact]
    public void CreateGenerator_ForOpenAi_MakesOneThatOffersTransparencyAndACapabilityChoiceAndAdvisesOnEditing()
    {
        IPromptImageGenerator generator = new OpenAiImageSetup { ApiKey = "key" }.CreateGenerator();

        Assert.Equal(PromptImageFeatures.Transparency | PromptImageFeatures.Capability | PromptImageFeatures.Editing | PromptImageFeatures.Mask | PromptImageFeatures.References, generator.Features);
        Assert.Contains("mask", generator.PromptGuide, StringComparison.Ordinal);
    }

    [Fact]
    public void CreateGenerator_ForStableDiffusion_MakesOneWithANegativePromptASeedAndTheUsualAdvice()
    {
        IPromptImageGenerator generator = new LocalImageSetup { Models = PromptImageModels.All("a") }.CreateGenerator();

        Assert.Equal(PromptImageFeatures.NegativePrompt | PromptImageFeatures.Seed | PromptImageFeatures.Editing | PromptImageFeatures.Mask | PromptImageFeatures.Strength, generator.Features);
        Assert.Contains("comma separated", generator.PromptGuide, StringComparison.Ordinal);
    }

    [Fact]
    public void CreateGenerator_ForAKindOfSetupTheLibraryDoesNotKnow_Fails()
        => PromptAssert.Refuses(PromptFailureKind.Configuration, () => new UnknownImageSetup().CreateGenerator());

    [Fact]
    public void Json_KeepsTheKindAndEveryValueTheApiKeyIncluded()
    {
        PromptImageSetup openAi = new OpenAiImageSetup { ApiKey = "secret" };
        PromptImageSetup stable = new LocalImageSetup { Server = new Uri("http://sd:7860/"), Models = new PromptImageModels { Fast = "a", Strong = "b" } };

        string openAiJson = JsonSerializer.Serialize(openAi);
        PromptImageSetup? openAiBack = JsonSerializer.Deserialize<PromptImageSetup>(openAiJson);
        PromptImageSetup? stableBack = JsonSerializer.Deserialize<PromptImageSetup>(JsonSerializer.Serialize(stable));

        Assert.Equal(openAi, openAiBack);
        Assert.Equal(stable, stableBack);
    }

    [Fact]
    public void CreateGenerator_ForStableDiffusion_OffersACapabilityChoiceOnlyWithDifferentCheckpoints()
    {
        IPromptImageGenerator same = new LocalImageSetup { Models = PromptImageModels.All("a") }.CreateGenerator();
        IPromptImageGenerator different = new LocalImageSetup { Models = new PromptImageModels { Fast = "a", Strong = "b" } }.CreateGenerator();

        Assert.False(same.Features.HasFlag(PromptImageFeatures.Capability));
        Assert.True(different.Features.HasFlag(PromptImageFeatures.Capability));
    }

    [Fact]
    public void Validate_AcceptsOneNamedOpenAiModelAndAnAddress()
        => new OpenAiImageSetup { ApiKey = "key", Models = new PromptImageModels { Strong = "gpt-image-9" }, BaseUrl = new Uri("https://proxy.example/v1") }.Validate();

    [Theory]
    [InlineData(" ", null)]
    [InlineData(null, "")]
    public void Validate_RefusesABlankOpenAiModel(string? fast, string? strong)
        => PromptAssert.Refuses(PromptFailureKind.Configuration, () => new OpenAiImageSetup { ApiKey = "key", Models = new PromptImageModels { Fast = fast, Strong = strong } }.Validate());

    [Theory]
    [InlineData("proxy.example/v1", UriKind.Relative)]
    [InlineData("ftp://proxy.example/v1", UriKind.Absolute)]
    public void Validate_RefusesAnOpenAiAddressThatIsNotOfAWebServer(string address, UriKind kind)
        => PromptAssert.Refuses(PromptFailureKind.Configuration, () => new OpenAiImageSetup { ApiKey = "key", BaseUrl = new Uri(address, kind) }.Validate());

    [Fact]
    public void Json_KeepsTheModelsAndAddressOfAnOpenAiSetupAndNamesTheModelsOfBothSetups()
    {
        PromptImageSetup openAi = new OpenAiImageSetup { ApiKey = "secret", Models = new PromptImageModels { Strong = "big" }, BaseUrl = new Uri("https://proxy.example/v1") };
        PromptImageSetup stable = new LocalImageSetup { Models = new PromptImageModels { Fast = "a", Strong = "b" } };
        JsonSerializerOptions options = new(JsonSerializerDefaults.Web);

        string openAiJson = JsonSerializer.Serialize(openAi, options);
        string stableJson = JsonSerializer.Serialize(stable, options);

        Assert.Equal(openAi, JsonSerializer.Deserialize<PromptImageSetup>(openAiJson, options));
        Assert.Equal(stable, JsonSerializer.Deserialize<PromptImageSetup>(stableJson, options));
        Assert.Contains("\"models\":{\"fast\":\"a\",\"strong\":\"b\"}", stableJson, StringComparison.Ordinal);
        Assert.Contains("\"baseUrl\":\"https://proxy.example/v1\"", openAiJson, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", openAi.ToString(), StringComparison.Ordinal);
    }

    private sealed record UnknownImageSetup : PromptImageSetup;
}
