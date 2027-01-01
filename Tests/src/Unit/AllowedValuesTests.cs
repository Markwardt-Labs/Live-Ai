namespace Markwardt.LiveAi.Tests.Unit;

public sealed class AllowedValuesTests
{
    private readonly FakePromptSession session = new();

    private PromptRequestOptions Allow(string path, params string[] values)
        => new() { AllowedValues = new Dictionary<string, IReadOnlyList<string>> { [path] = values } };

    private JsonElement Property(params string[] path)
        => path.Aggregate(session.Prompts[^1].Schema!.Value, (schema, name) => name == "[]" ? schema.GetProperty("items") : schema.GetProperty("properties").GetProperty(name));

    private IEnumerable<string?> Values(JsonElement property)
        => property.GetProperty("enum").EnumerateArray().Select(value => value.GetString());

    [Fact]
    public async Task APropertyOfATypedAnswer_IsNarrowedInTheSchema()
    {
        session.Reply(new Answer("red", 1));

        await session.Request<Answer>("pick", Allow("summary", "red", "blue"));

        Assert.Equal(["red", "blue"], Values(Property("summary")));
    }

    [Fact]
    public async Task AnAnswerThatIsNotAnObject_IsNarrowedByTheEmptyPath()
    {
        session.Reply("""{"value":"red"}""").Reply("""{"value":["blue"]}""");

        Assert.Equal("red", await session.Request<string>("pick", Allow(string.Empty, "red", "blue")));
        Assert.Equal(["red", "blue"], Values(Property("value")));
        Assert.Equal(["blue"], await session.Request("pick", GeneratedJson.Default.ListString, Allow(string.Empty, "red", "blue")));
        Assert.Equal(["red", "blue"], Values(Property("value", "[]")));
    }

    [Fact]
    public async Task AListOfObjects_IsNarrowedByThePathWithinItsEntries()
    {
        session.Reply("""{"value":[{"summary":"red","score":1}]}""");

        await session.Request<List<Answer>>("pick", Allow("summary", "red"));

        Assert.Equal(["red"], Values(Property("value", "[]", "summary")));
    }

    [Fact]
    public async Task AGivenSchema_IsNarrowed()
    {
        session.Reply("""{"color":"red"}""");

        await session.Request("pick", Allow("color", "red") with { Schema = JsonElement.Parse("""{"type":"object","properties":{"color":{"type":"string"}},"required":["color"]}""") });

        Assert.Equal(["red"], Values(Property("color")));
    }

    [Fact]
    public async Task AValueThatIsNotAllowed_DoesNotFollowTheSchema()
    {
        session.Reply(new Answer("green", 1));

        PromptException failure = await PromptAssert.Fails(PromptFailureKind.InvalidOutput, () => session.Request<Answer>("pick", Allow("summary", "red")));

        Assert.Contains("$.summary", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhatCannotBeNarrowed_IsRefusedBeforeAnythingIsAsked()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => session.Request("pick", Allow(string.Empty, "red")));
        await Assert.ThrowsAsync<ArgumentException>(() => session.Request<Answer>("pick", Allow("sumary", "red")));
        await Assert.ThrowsAsync<ArgumentException>(() => session.Request<Answer>("pick", Allow("summary")));

        Assert.Empty(session.Prompts);
    }
}
