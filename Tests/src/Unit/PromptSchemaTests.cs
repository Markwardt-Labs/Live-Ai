namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptSchemaTests
{
    private readonly PromptSchema schemas = new();

    private JsonElement Json(string text)
        => JsonDocument.Parse(text).RootElement.Clone();

    [Theory]
    [InlineData("""{"type":"string"}""", "\"a\"", true)]
    [InlineData("""{"type":"string"}""", "1", false)]
    [InlineData("""{"type":["string","null"]}""", "null", true)]
    [InlineData("""{"type":"integer"}""", "2", true)]
    [InlineData("""{"type":"integer"}""", "2.5", false)]
    [InlineData("""{"type":"number"}""", "2.5", true)]
    [InlineData("""{"type":"boolean"}""", "\"true\"", false)]
    [InlineData("""{"enum":["a","b"]}""", "\"b\"", true)]
    [InlineData("""{"enum":["a","b"]}""", "\"c\"", false)]
    [InlineData("""{"const":{"a":1}}""", """{"a":1}""", true)]
    [InlineData("""{"const":{"a":1}}""", """{"a":2}""", false)]
    [InlineData("""{"anyOf":[{"type":"string"},{"type":"null"}]}""", "null", true)]
    [InlineData("""{"anyOf":[{"type":"string"},{"type":"null"}]}""", "1", false)]
    [InlineData("""{"oneOf":[{"type":"integer"},{"type":"number"}]}""", "1", false)]
    [InlineData("""{"oneOf":[{"type":"integer"},{"type":"number"}]}""", "1.5", true)]
    [InlineData("""{"allOf":[{"type":"integer"},{"enum":[2]}]}""", "1", false)]
    [InlineData("""{"not":{"type":"string"}}""", "\"a\"", false)]
    [InlineData("""{"type":"array","items":{"type":"integer"}}""", "[1,2]", true)]
    [InlineData("""{"type":"array","items":{"type":"integer"}}""", "[1,\"2\"]", false)]
    [InlineData("""{"type":"object","properties":{"a":{"type":"string"}},"required":["a"]}""", "{}", false)]
    [InlineData("""{"type":"object","properties":{},"additionalProperties":false}""", """{"a":1}""", false)]
    [InlineData("""{"type":"object","additionalProperties":{"type":"integer"}}""", """{"a":1}""", true)]
    [InlineData("""{"type":"object","additionalProperties":{"type":"integer"}}""", """{"a":"1"}""", false)]
    [InlineData("""{"$defs":{"n":{"type":"integer"}},"type":"object","properties":{"a":{"$ref":"#/$defs/n"}}}""", """{"a":"1"}""", false)]
    [InlineData("""{"type":"object","properties":{"next":{"anyOf":[{"$ref":"#"},{"type":"null"}]},"v":{"type":"integer"}},"required":["v"]}""", """{"v":1,"next":{"v":2,"next":{"v":"3"}}}""", false)]
    [InlineData("""{"type":"string","maxLength":5,"pattern":"x"}""", "\"a\"", true)]
    public void Read_ChecksTheAnswerAgainstTheSchema(string schema, string answer, bool fits)
        => Assert.Equal(fits, schemas.Read(Json(schema), answer).Problem is null);

    [Fact]
    public void Read_SaysWhereTheAnswerIsWrong()
    {
        (string _, string? problem) = schemas.Read(Json("""{"type":"object","properties":{"list":{"type":"array","items":{"type":"object","properties":{"n":{"type":"integer"}},"required":["n"]}}}}"""), """{"list":[{"n":1},{}]}""");

        Assert.Equal("$.list[1]: missing the property 'n'.", problem);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sure, here it is")]
    public void Read_NoJson_IsWrong(string? answer)
        => Assert.NotNull(schemas.Read(Json("""{"type":"object"}"""), answer).Problem);

    [Fact]
    public void Read_ANullThatMayBeLeftOutAndMayNotBeNull_IsLeftOut()
    {
        JsonElement schema = Json("""{"type":"object","properties":{"a":{"type":"string"},"b":{"type":["string","null"]},"inner":{"type":"array","items":{"type":"object","properties":{"c":{"type":"integer"}}}}}}""");

        (string answer, string? problem) = schemas.Read(schema, """{"a":null,"b":null,"inner":[{"c":null}]}""");

        Assert.Null(problem);
        Assert.Equal("""{"b":null,"inner":[{}]}""", answer);
    }

    [Fact]
    public void Read_ARequiredNull_IsKeptAndWrong()
    {
        (string answer, string? problem) = schemas.Read(Json("""{"type":"object","properties":{"a":{"type":"string"}},"required":["a"]}"""), """{"a":null}""");

        Assert.NotNull(problem);
        Assert.Equal("""{"a":null}""", answer);
    }

    [Theory]
    [InlineData("""{"type":"object","properties":{"a":{"$ref":"#/properties/a"}}}""")]
    [InlineData("""{"type":"object","$defs":{"x":{"anyOf":[{"type":"null"},{"$ref":"#/$defs/y"}]},"y":{"$ref":"#/$defs/x"}}}""")]
    [InlineData("""{"type":"object","allOf":[{"$ref":"#"}]}""")]
    [InlineData("""{"type":"object","properties":{"a":{"$ref":"#/$defs/none"}}}""")]
    [InlineData("""{"type":"object","properties":{"a":{"$ref":"https://elsewhere.test/schema"}}}""")]
    public void Check_ASchemaThatCannotBeChecked_IsRefused(string schema)
        => Assert.Throws<ArgumentException>(() => schemas.Check(Json(schema)));

    [Fact]
    public void Check_ARecursiveSchema_IsTaken()
        => schemas.Check(Json("""{"type":"object","properties":{"children":{"type":"array","items":{"$ref":"#"}},"next":{"anyOf":[{"$ref":"#"},{"type":"null"}]}}}"""));

    [Fact]
    public void Check_TheSchemaOfAWrappedRecursiveType_IsTaken()
    {
        (JsonElement schema, bool wrapped) = PromptJson.Output(PromptJson.Reflected<List<Node>>());

        Assert.True(wrapped);
        schemas.Check(schema);
        Assert.Null(schemas.Read(schema, """{"value":[{"children":[{"children":[]}]}]}""").Problem);
        Assert.NotNull(schemas.Read(schema, """{"value":[{"children":[{"children":1}]}]}""").Problem);
    }

    [Theory]
    [InlineData("""{"a":1}""", """{"a":1}""")]
    [InlineData("```json\n{\"a\":1}\n```", """{"a":1}""")]
    [InlineData("Here it is: {\"a\":{\"b\":\"}\"}} and done.", """{"a":{"b":"}"}}""")]
    [InlineData("Using {braces}, the answer is {\"a\":2}", """{"a":2}""")]
    [InlineData("no object here", "no object here")]
    public void Bare_TakesWhatIsAroundTheObjectAway(string reply, string bare)
        => Assert.Equal(bare, schemas.Bare(reply));

    private sealed record Node(List<Node> Children);

    [Fact]
    public void Read_APropertyGivenTwice_IsWrongInsteadOfAnException()
        => Assert.NotNull(schemas.Read(Json("""{"type":"object","properties":{"a":{"type":"string"}}}"""), """{"a":null,"a":"x"}""").Problem);

    [Fact]
    public void ReadArguments_TakesNamesAndChoicesThatDifferInCaseOnlyAsTheSchemaWritesThem()
    {
        JsonElement schema = Json("""{"type":"object","properties":{"old_path":{"type":"string"},"level":{"enum":["Low","High"]},"list":{"type":"array","items":{"enum":["a"]}}},"required":["old_path"]}""");

        (JsonElement arguments, string? problem) = schemas.ReadArguments(schema, Json("""{"Old_Path":"X","level":"high","list":["A"],"other":1}"""));

        Assert.Null(problem);
        Assert.True(JsonElement.DeepEquals(Json("""{"old_path":"X","level":"High","list":["a"],"other":1}"""), arguments));
        Assert.NotNull(schemas.Read(schema, """{"old_path":"X","level":"high"}""").Problem);
    }

    [Theory]
    [InlineData("""{"type":5}""")]
    [InlineData("""{"type":"object","properties":[]}""")]
    [InlineData("""{"type":"object","properties":{"a":{"enum":"x"}}}""")]
    [InlineData("""{"type":"object","required":[1]}""")]
    [InlineData("""{"type":"object","properties":{"a":{"$ref":1}}}""")]
    [InlineData("""{"type":"object","properties":{"a":{"anyOf":{}}}}""")]
    public void Check_RefusesAKeywordWithAValueItCannotHave(string schema)
        => Assert.Throws<ArgumentException>(() => schemas.Check(Json(schema)));

    [Fact]
    public void Narrow_AllowsOnlyTheGivenValues_ThroughListsReferencesAndNulls()
    {
        PromptSchema schemas = new();
        JsonElement schema = PromptJson.Schema(PromptJson.Reflected<Order>());
        JsonElement narrowed = schemas.Narrow(schema, new Dictionary<string, IReadOnlyList<string>> { ["customer"] = ["ann", "bob"], ["lines.product"] = ["tea"], ["next.customer"] = ["cat"] });

        schemas.Check(narrowed);
        Assert.Null(schemas.Read(narrowed, """{"customer":"ann","lines":[{"product":"tea"}],"next":{"customer":"cat","lines":[],"next":null}}""").Problem);
        Assert.Equal("$.customer: has to be one of \"ann\", \"bob\", null.", schemas.Read(narrowed, """{"customer":"cat","lines":[],"next":null}""").Problem);
        Assert.Equal("$.lines[0].product: has to be one of \"tea\".", schemas.Read(narrowed, """{"customer":null,"lines":[{"product":"milk"}],"next":null}""").Problem);
        Assert.Contains("$.next.customer: has to be one of \"cat\"", schemas.Read(narrowed, """{"customer":"ann","lines":[],"next":{"customer":"ann","lines":[],"next":null}}""").Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Narrow_APropertyThatIsNotThere_IsRefused()
    {
        JsonElement schema = PromptJson.Schema(PromptJson.Reflected<Order>());

        Assert.Throws<ArgumentException>(() => new PromptSchema().Narrow(schema, new Dictionary<string, IReadOnlyList<string>> { ["lines.price"] = ["1"] }));
        Assert.Throws<ArgumentException>(() => new PromptSchema().Narrow(schema, new Dictionary<string, IReadOnlyList<string>> { ["customer"] = [] }));
    }

    private sealed record Order(string? Customer, IReadOnlyList<Line> Lines, Order? Next);

    private sealed record Line(string Product);
}
