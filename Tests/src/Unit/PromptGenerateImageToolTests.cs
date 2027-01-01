namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptGenerateImageToolTests
{
    private readonly IStore store = new MemoryStore();

    private readonly FakeImageGenerator generator = new();

    private PromptTool Tool()
        => new ImageTools().CreateGenerate(store, generator);

    private async Task<string> Run(string json, PromptTool? tool = null)
        => await (tool ?? Tool()).Run(JsonDocument.Parse(json).RootElement, CancellationToken.None);

    private async Task<bool> Has(string path)
    {
        try
        {
            _ = await store.GetSize(path);
            return true;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }

    [Theory]
    [InlineData((int)(PromptImageFeatures.None), new[] { "prompt", "path", "width", "height", "quality", "count" })]
    [InlineData((int)(PromptImageFeatures.Transparency), new[] { "prompt", "path", "width", "height", "quality", "count", "transparent" })]
    [InlineData((int)(PromptImageFeatures.NegativePrompt | PromptImageFeatures.Seed), new[] { "prompt", "path", "width", "height", "quality", "count", "negative_prompt", "seed" })]
    [InlineData((int)(PromptImageFeatures.Capability | PromptImageFeatures.Transparency), new[] { "prompt", "path", "width", "height", "quality", "count", "capability", "transparent" })]
    public void Create_OffersOnlyWhatTheGeneratorCanDo(int features, string[] expected)
    {
        generator.Features = (PromptImageFeatures)features;

        Assert.Equal(expected, Tool().InputSchema.GetProperty("properties").EnumerateObject().Select(property => property.Name));
    }

    [Fact]
    public void Create_AddsTheAdviceOfTheGeneratorToTheDescription()
    {
        generator.PromptGuide = "Use short phrases.";

        Assert.EndsWith("Use short phrases.", Tool().Description, StringComparison.Ordinal);
        Assert.Contains("view_image", Tool().Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_SavesTheImageWhereTheAiSaysWithTheExtensionOfWhatWasMade()
    {
        generator.Make = _ => [new PromptImageResult { Content = FakeImageGenerator.Jpeg, Seed = 7 }];

        string text = await Run("""{"prompt":"a fox","path":"art/fox.png"}""");

        Assert.Equal("Saved art/fox.jpg (7 bytes, seed 7).", text);
        Assert.Equal(FakeImageGenerator.Jpeg, await store.ReadBytes("art/fox.jpg"));
        Assert.False(await Has("art/fox.png"));
        Assert.Equal("a fox", generator.Requests.Single().Prompt);
    }

    [Theory]
    [InlineData("fox", "fox.png")]
    [InlineData("fox.PNG", "fox.png")]
    [InlineData("./a//fox", "a/fox.png")]
    public async Task Run_AddsOrCorrectsTheExtensionAndCleansThePath(string asked, string saved)
    {
        await Run($$"""{"prompt":"x","path":"{{asked}}"}""");

        Assert.True(await Has(saved));
    }

    [Fact]
    public async Task Run_NumbersSeveralImagesAndReportsTheirSeeds()
    {
        string text = await Run("""{"prompt":"x","path":"fox.png","count":3}""");

        Assert.Equal("Saved fox-1.png (11 bytes, seed 100).\nSaved fox-2.png (11 bytes, seed 101).\nSaved fox-3.png (11 bytes, seed 102).", text);
        Assert.Equal(3, generator.Requests.Single().Count);
    }

    [Fact]
    public async Task Run_PassesWhatTheGeneratorSupportsAndLeavesOutWhatItDoesNot()
    {
        generator.Features = PromptImageFeatures.Transparency | PromptImageFeatures.Seed;

        await Run("""{"prompt":"x","path":"a.png","width":640,"height":480,"quality":"high","transparent":true,"negative_prompt":"blur","seed":9}""");

        PromptImageRequest request = generator.Requests.Single();
        Assert.Equal((640, 480, PromptImageQuality.High, true, null, 9L), (request.Width, request.Height, request.Quality, request.Transparent, request.NegativePrompt, request.Seed));
    }

    [Theory]
    [InlineData("fast", PromptImageCapability.Fast)]
    [InlineData("STRONG", PromptImageCapability.Strong)]
    public async Task Run_PassesTheCapabilityTheAiChoseForTheTask(string asked, PromptImageCapability expected)
    {
        generator.Features = PromptImageFeatures.Capability;

        await Run($$"""{"prompt":"x","path":"a.png","capability":"{{asked}}"}""");

        Assert.Equal(expected, generator.Requests.Single().Capability);
    }

    [Fact]
    public async Task Run_WithoutACapabilityOrWithAnUnknownOneLeavesTheChoiceToTheGenerator()
    {
        generator.Features = PromptImageFeatures.Capability;

        await Run("""{"prompt":"x","path":"a.png"}""");
        await Run("""{"prompt":"x","path":"b.png","capability":"ultra"}""");

        Assert.All(generator.Requests, request => Assert.Null(request.Capability));
    }

    [Fact]
    public async Task Run_IgnoresACapabilityWhenTheGeneratorHasOnlyOneModel()
    {
        await Run("""{"prompt":"x","path":"a.png","capability":"strong"}""");

        Assert.Null(generator.Requests.Single().Capability);
    }

    [Fact]
    public void Create_ExplainsTheCapabilityChoiceToTheAi()
    {
        generator.Features = PromptImageFeatures.Capability;

        JsonElement capability = Tool().InputSchema.GetProperty("properties").GetProperty("capability");

        Assert.Equal(["fast", "strong"], capability.GetProperty("enum").EnumerateArray().Select(value => value.GetString()));
        string description = capability.GetProperty("description").GetString()!;
        Assert.Contains("final ones included", description, StringComparison.Ordinal);
        Assert.Contains("dense text", description, StringComparison.Ordinal);
        Assert.DoesNotContain("cheap", description, StringComparison.Ordinal);
        Assert.DoesNotContain("edits", description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_ForAGeneratorWithoutFeaturesIgnoresTheArgumentsOfThem()
    {
        await Run("""{"prompt":"x","path":"a.png","transparent":true,"negative_prompt":"blur","seed":9}""");

        PromptImageRequest request = generator.Requests.Single();
        Assert.Equal((false, null, null, PromptImageQuality.Standard), (request.Transparent, request.NegativePrompt, request.Seed, request.Quality));
    }

    [Theory]
    [InlineData("""{"prompt":"x","path":"a.png","count":0}""", 1)]
    [InlineData("""{"prompt":"x","path":"a.png","count":99}""", 4)]
    [InlineData("""{"prompt":"x","path":"a.png"}""", 1)]
    public async Task Run_KeepsTheCountFromOneToFour(string json, int expected)
    {
        await Run(json);

        Assert.Equal(expected, generator.Requests.Single().Count);
    }

    [Fact]
    public async Task Run_KeepsTheSizeWithinWhatIsSensible()
    {
        await Run("""{"prompt":"x","path":"a.png","width":5,"height":99999}""");

        PromptImageRequest request = generator.Requests.Single();
        Assert.Equal((64, 4096), (request.Width, request.Height));
    }

    [Theory]
    [InlineData(500, "500 bytes")]
    [InlineData(2048, "2 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(3 * 1024 * 1024, "3 MB")]
    public async Task Run_SaysTheSizeInUnitsThatDoNotMakeASmallImageLookEmpty(int length, string expected)
    {
        generator.Make = _ => [new PromptImageResult { Content = new byte[length].Select((_, index) => index < FakeImageGenerator.Png.Length ? FakeImageGenerator.Png[index] : (byte)0).ToArray() }];

        Assert.Equal($"Saved a.png ({expected}).", await Run("""{"prompt":"x","path":"a.png"}"""));
    }

    [Fact]
    public async Task Run_NeverReplacesAnImageAndAsksNothingOfTheGeneratorWhenOneIsThere()
    {
        await store.WriteBytes("fox.png", [1]);

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Run("""{"prompt":"x","path":"fox.png"}"""));

        Assert.Contains("already there", exception.Message, StringComparison.Ordinal);
        Assert.Empty(generator.Requests);
        Assert.Equal(new byte[] { 1 }, await store.ReadBytes("fox.png"));
    }

    [Fact]
    public async Task Run_SavesIntoAMountedFolderThroughTheStoreOfTheSession()
    {
        IStore art = new MemoryStore();
        MountedStore mounted = new(null, new Dictionary<string, IStore> { ["art"] = art });
        PromptTool tool = new ImageTools().CreateGenerate(mounted, generator);

        string text = await Run("""{"prompt":"x","path":"art/icons/fox.png"}""", tool);

        Assert.Equal("Saved art/icons/fox.png (11 bytes, seed 100).", text);
        Assert.Equal(FakeImageGenerator.Png, await art.ReadBytes("icons/fox.png"));
    }

    [Theory]
    [InlineData("fox.gif", 1)]
    [InlineData("fox.webp", 1)]
    [InlineData("fox-2.png", 3)]
    [InlineData("fox-3.jpg", 3)]
    public async Task Run_RefusesWhenAnyFileItMightWriteIsThereBeforeSpendingAnything(string taken, int count)
    {
        await store.WriteBytes(taken, [1]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Run($$"""{"prompt":"x","path":"fox.png","count":{{count}}}"""));

        Assert.Empty(generator.Requests);
    }

    [Fact]
    public async Task Run_RefusesAPathThatIsEmptyAndAPromptThatIsEmpty()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run("""{"prompt":"x","path":" "}"""));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run("""{"prompt":"  ","path":"a.png"}"""));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run("""{"path":"a.png"}"""));
        Assert.Empty(generator.Requests);
    }

    [Fact]
    public async Task Run_RefusesSomethingThatIsNotAnImageAndAGeneratorThatMadeNone()
    {
        generator.Make = _ => [new PromptImageResult { Content = new byte[] { 1, 2, 3 } }];
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run("""{"prompt":"x","path":"a.png"}"""));
        generator.Make = _ => [];

        InvalidOperationException none = await Assert.ThrowsAsync<InvalidOperationException>(() => Run("""{"prompt":"x","path":"b.png"}"""));

        Assert.Contains("no image", none.Message, StringComparison.Ordinal);
        Assert.False(await Has("a.png"));
    }

    [Fact]
    public async Task Run_SavesNothingWhenAnyOfSeveralImagesIsNotAnImage()
    {
        generator.Make = _ => [new PromptImageResult { Content = FakeImageGenerator.Png }, new PromptImageResult { Content = new byte[] { 1, 2, 3 } }];

        await Assert.ThrowsAsync<InvalidOperationException>(() => Run("""{"prompt":"x","path":"fox","count":2}"""));

        Assert.False(await Has("fox-1.png"));
    }

    [Fact]
    public async Task Run_NamesTheImagesAlreadySavedWhenALaterOneCannotBe()
    {
        await store.WriteBytes("fox-2.png", [1]);
        generator.Make = _ => [new PromptImageResult { Content = FakeImageGenerator.Png }, new PromptImageResult { Content = FakeImageGenerator.Png }];

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Run("""{"prompt":"x","path":"fox"}"""));

        Assert.Contains("fox-2.png", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Saved fox-1.png", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_PassesOnTheReasonAGeneratorFailsWith()
    {
        generator.Make = _ => throw new InvalidOperationException("The service refused the prompt.");

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Run("""{"prompt":"x","path":"a.png"}"""));

        Assert.Equal("The service refused the prompt.", exception.Message);
    }

    private PromptTool Editor(PromptImageFeatures features = PromptImageFeatures.Editing | PromptImageFeatures.Mask | PromptImageFeatures.References | PromptImageFeatures.Strength | PromptImageFeatures.Capability, IStore? files = null)
    {
        generator.Features = features;
        return new ImageTools().CreateGenerate(files ?? store, generator, true);
    }

    private async Task Put(string path, byte[] content)
    {
        await using Stream stream = await store.Open(path, StoreOpenMode.Replace);
        await stream.WriteAsync(content);
    }

    private IEnumerable<string> Arguments(PromptTool tool)
        => tool.InputSchema.GetProperty("properties").EnumerateObject().Select(property => property.Name);

    [Theory]
    [InlineData((int)PromptImageFeatures.Editing, new[] { "images" })]
    [InlineData((int)(PromptImageFeatures.Editing | PromptImageFeatures.Mask), new[] { "images", "mask" })]
    [InlineData((int)(PromptImageFeatures.Editing | PromptImageFeatures.Strength), new[] { "images", "strength" })]
    [InlineData((int)(PromptImageFeatures.Mask | PromptImageFeatures.Strength), new string[0])]
    public void Create_ForEditing_OffersWhatTheGeneratorCanDoWithImages(int features, string[] expected)
        => Assert.Equal(expected, Arguments(Editor((PromptImageFeatures)features)).Where(name => name is "images" or "mask" or "strength"));

    [Fact]
    public void Create_WhenEditingIsNotAllowed_OffersNoImagesAlsoForAGeneratorThatEdits()
    {
        generator.Features = PromptImageFeatures.Editing | PromptImageFeatures.Mask | PromptImageFeatures.Strength;

        Assert.DoesNotContain(Arguments(Tool()), name => name is "images" or "mask" or "strength");
        Assert.DoesNotContain("edits existing", Tool().Description, StringComparison.Ordinal);
        Assert.Contains("edits existing", Editor().Description, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_ForEditing_TellsThatTheStrongModelIsForPreciseEdits()
        => Assert.Contains("precise edits", Editor().InputSchema.GetProperty("properties").GetProperty("capability").GetProperty("description").GetString(), StringComparison.Ordinal);

    [Fact]
    public async Task Run_WithImages_GivesTheGeneratorTheirContentsAndSavesANewFileLeavingTheOriginal()
    {
        byte[] original = TestImages.Png(8, 8);
        byte[] mask = TestImages.Png(8, 8);
        mask[^1] = 1;
        await Put("cat.png", original);
        await Put("hat.jpg", FakeImageGenerator.Jpeg);
        await Put("mask.png", mask);

        await Run("""{"prompt":"add the hat","path":"cat-2","images":["cat.png","hat.jpg"],"mask":"mask.png","strength":7}""", Editor());

        PromptImageRequest request = generator.Requests.Single();
        Assert.Equal([original, FakeImageGenerator.Jpeg], request.Images.Select(image => image.ToArray()));
        Assert.Equal(mask, request.Mask!.Value.ToArray());
        Assert.Equal(1.0, request.Strength);
        Assert.Equal(original, await store.ReadBytes("cat.png"));
        Assert.True(await Has("cat-2.png"));
    }

    [Fact]
    public async Task Run_AnEditOverItsOriginal_IsRefused()
    {
        await Put("cat.png", FakeImageGenerator.Png);

        await Assert.ThrowsAnyAsync<Exception>(() => Run("""{"prompt":"x","path":"cat.png","images":["cat.png"]}""", Editor()));

        Assert.Empty(generator.Requests);
    }

    [Theory]
    [InlineData("""{"prompt":"x","path":"b","mask":"cat.png"}""", "goes with images")]
    [InlineData("""{"prompt":"x","path":"b","strength":0.5}""", "goes with images")]
    [InlineData("""{"prompt":"x","path":"b","images":["notes.png"]}""", "not a PNG, JPEG or WebP")]
    [InlineData("""{"prompt":"x","path":"b","images":["moving.gif"]}""", "not a PNG, JPEG or WebP")]
    [InlineData("""{"prompt":"x","path":"b","images":["huge.png"]}""", "huge.png")]
    [InlineData("""{"prompt":"x","path":"b","images":["missing.png"]}""", "missing.png")]
    public async Task Run_WithInputThatCannotBeUsed_IsRefused(string arguments, string expected)
    {
        await Put("cat.png", FakeImageGenerator.Png);
        await Put("notes.png", "just text"u8.ToArray());
        await Put("moving.gif", "GIF89a......"u8.ToArray());
        await Put("huge.png", [.. FakeImageGenerator.Png, .. new byte[5 * 1024 * 1024]]);

        Exception refused = await Assert.ThrowsAnyAsync<Exception>(() => Run(arguments, Editor()));

        Assert.Contains(expected, refused.Message, StringComparison.Ordinal);
        Assert.Empty(generator.Requests);
    }

    [Theory]
    [InlineData((int)PromptImageFeatures.Editing, """{"prompt":"x","path":"b","images":["cat.png","cat.png"]}""", "one image")]
    [InlineData((int)PromptImageFeatures.Editing, """{"prompt":"x","path":"b","images":["cat.png"],"mask":"cat.png"}""", "mask cannot")]
    [InlineData((int)PromptImageFeatures.None, """{"prompt":"x","path":"b","images":["cat.png"]}""", "cannot be edited")]
    public async Task Run_WithWhatTheGeneratorCannotDo_IsRefused(int features, string arguments, string expected)
    {
        await Put("cat.png", FakeImageGenerator.Png);

        Exception refused = await Assert.ThrowsAnyAsync<Exception>(() => Run(arguments, Editor((PromptImageFeatures)features)));

        Assert.Contains(expected, refused.Message, StringComparison.Ordinal);
        Assert.Empty(generator.Requests);
    }

    [Fact]
    public async Task Run_ReadsImagesThroughTheStoreOfTheSessionSoItsLimitsApply()
    {
        using TempFolder temp = new();
        string outside = temp.Combine("outside.png");
        await File.WriteAllBytesAsync(outside, FakeImageGenerator.Png);
        IStore confined = new DiskStore(Directory.CreateDirectory(temp.Combine("project")).FullName, true);

        await Assert.ThrowsAnyAsync<Exception>(() => Run($$"""{"prompt":"x","path":"b","images":["{{outside}}"]}""", Editor(files: confined)));

        Assert.Empty(generator.Requests);
    }

}
