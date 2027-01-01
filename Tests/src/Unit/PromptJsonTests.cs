namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptJsonTests
{
    [Fact]
    public void Schema_DescribesTheTypeAsAnObjectWithItsProperties()
    {
        JsonElement schema = PromptJson.Schema(PromptJson.Reflected<Answer>());

        Assert.Equal("object", schema.GetProperty("type").GetString());
        JsonElement properties = schema.GetProperty("properties");
        Assert.Equal("string", properties.GetProperty("summary").GetProperty("type").GetString());
        Assert.Equal("integer", properties.GetProperty("score").GetProperty("type").GetString());
        Assert.Contains("summary", schema.GetProperty("required").EnumerateArray().Select(name => name.GetString()));
        Assert.Contains("score", schema.GetProperty("required").EnumerateArray().Select(name => name.GetString()));
        Assert.DoesNotContain("details", schema.GetProperty("required").EnumerateArray().Select(name => name.GetString()));
    }

    [Fact]
    public void Schema_WritesAPropertyOfAnyValueAsAnEmptySchemaBecauseStrictToolParsersRefuseABoolean()
    {
        JsonElement properties = PromptJson.Schema(PromptJson.Reflected<AnyBox>()).GetProperty("properties");

        Assert.Equal(JsonValueKind.Object, properties.GetProperty("value").ValueKind);
        Assert.Empty(properties.GetProperty("value").EnumerateObject());
    }

    private sealed record AnyBox(JsonElement Value);

    [Fact]
    public void Schema_DescribesACollectionOfAnyValueWithoutABooleanItemSchema()
    {
        JsonElement list = PromptJson.Schema(PromptJson.Reflected<AnyCollections>()).GetProperty("properties").GetProperty("list");

        Assert.Equal("array", list.GetProperty("type").GetString());
        Assert.False(list.TryGetProperty("items", out JsonElement items) && items.ValueKind is JsonValueKind.True or JsonValueKind.False);
    }

    private sealed record AnyCollections(List<JsonElement> List, Dictionary<string, JsonElement> Map);

    [Fact]
    public void Schema_WritesEnumsAsTheirNames()
    {
        JsonElement schema = PromptJson.Schema(PromptJson.Reflected<Question>());

        Assert.Equal(["Low", "High"], schema.GetProperty("properties").GetProperty("level").GetProperty("enum").EnumerateArray().Select(name => name.GetString()));
        Assert.Equal("array", schema.GetProperty("properties").GetProperty("items").GetProperty("type").GetString());
    }

    [Theory]
    [InlineData(typeof(string), "string")]
    [InlineData(typeof(int), "integer")]
    [InlineData(typeof(string[]), "array")]
    [InlineData(typeof(List<string>), "array")]
    public void Output_OfATypeThatIsNotAnObject_IsAnObjectWithOneRequiredValueProperty(Type type, string kind)
    {
        (JsonElement schema, bool wrapped) = PromptJson.Output(PromptJson.Reflected(type));

        Assert.True(wrapped);
        Assert.Equal("object", schema.GetProperty("type").GetString());
        Assert.Equal(kind, schema.GetProperty("properties").GetProperty("value").GetProperty("type").GetString());
        Assert.Equal(["value"], schema.GetProperty("required").EnumerateArray().Select(name => name.GetString()));
        Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
    }

    [Fact]
    public void Output_OfAnObjectType_IsItsOwnSchemaAndNotWrapped()
    {
        (JsonElement schema, bool wrapped) = PromptJson.Output(PromptJson.Reflected<Answer>());

        Assert.False(wrapped);
        Assert.Equal(PromptJson.Schema(PromptJson.Reflected<Answer>()).GetRawText(), schema.GetRawText());
    }

    [Fact]
    public void Deserialize_OfAWrappedAnswer_ReadsTheValueProperty()
    {
        Assert.Equal(["a", "b"], PromptJson.Deserialize(["thinking", """{"value":["a","b"]}"""], true, PromptJson.Reflected<string[]>()));
        Assert.Equal(7, PromptJson.Deserialize(["""{"value":7}"""], true, PromptJson.Reflected<int>()));
        Assert.Equal(Level.High, PromptJson.Deserialize(["""{"value":"High"}"""], true, PromptJson.Reflected<Level>()));
    }

    [Theory]
    [InlineData("""{"other":1}""")]
    [InlineData("""[1]""")]
    [InlineData("""{"value":"not a number"}""")]
    [InlineData("""{"value":null}""")]
    [InlineData("not json")]
    public void Deserialize_OfAWrappedAnswerThatIsWrong_FailsWithTheOutputError(string text)
    {
        PromptException exception = Assert.Throws<PromptException>(() => PromptJson.Deserialize([text], true, PromptJson.Reflected<int>()));

        Assert.Equal(text, exception.Output);
    }

    [Fact]
    public void Deserialize_OfAWrappedAnswerWithNoMessages_FailsWithTheNoOutputError()
        => Assert.Contains("wrote no structured output", Assert.Throws<PromptException>(() => PromptJson.Deserialize([], true, PromptJson.Reflected<int>())).Message);

    [Theory]
    [InlineData(typeof(string))]
    [InlineData(typeof(int))]
    [InlineData(typeof(List<string>))]
    [InlineData(typeof(string[]))]
    public void Schema_RejectsATypeThatIsNotAnObject(Type type)
        => Assert.Throws<ArgumentException>(() => PromptJson.Schema(PromptJson.Reflected(type)));

    [Fact]
    public void Serialize_WritesTheRuntimeTypeInCamelCaseWithEnumNames()
    {
        object input = new Question("sort", ["b", "a"], Level.High);

        Assert.Equal("""{"task":"sort","items":["b","a"],"level":"High"}""", PromptJson.Serialize(input));
    }

    [Fact]
    public void Deserialize_ReadsTheLastMessage()
    {
        Answer answer = PromptJson.Deserialize(["working on it", """{"summary":"done","score":7,"details":{"note":"n"}}"""], false, PromptJson.Reflected<Answer>());

        Assert.Equal(new Answer("done", 7, new Details("n")), answer);
    }

    [Fact]
    public void Deserialize_WithoutMessages_Throws()
    {
        PromptException exception = Assert.Throws<PromptException>(() => PromptJson.Deserialize([], false, PromptJson.Reflected<Answer>()));

        Assert.Null(exception.Output);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"summary":"missing the score"}""")]
    [InlineData("""{"summary":"x","score":"seven"}""")]
    [InlineData("null")]
    public void Deserialize_WhenTheAnswerIsNotTheType_ThrowsWithTheAnswer(string output)
    {
        PromptException exception = Assert.Throws<PromptException>(() => PromptJson.Deserialize([output], false, PromptJson.Reflected<Answer>()));

        Assert.Equal(output, exception.Output);
    }

    [Fact]
    public void Schema_CarriesTheDescriptionsOfTypesPropertiesAndParameters()
    {
        JsonElement schema = PromptJson.Schema(PromptJson.Reflected<Described>());
        JsonElement properties = schema.GetProperty("properties");

        Assert.Equal("A thing.", schema.GetProperty("description").GetString());
        Assert.Equal("By parameter.", properties.GetProperty("first").GetProperty("description").GetString());
        Assert.Equal("By property.", properties.GetProperty("second").GetProperty("description").GetString());
        Assert.Equal("Any value.", properties.GetProperty("any").GetProperty("description").GetString());
        Assert.Equal("How much.", properties.GetProperty("amount").GetProperty("description").GetString());
        Assert.Equal("How much.", properties.GetProperty("amounts").GetProperty("items").GetProperty("description").GetString());
        Assert.Equal("The next one.", properties.GetProperty("next").GetProperty("description").GetString());
        Assert.False(properties.GetProperty("plain").TryGetProperty("description", out JsonElement _));
        Assert.Equal("A thing.", PromptTool.Create<Described, string>("t", "d", (_, _) => Task.FromResult("x")).InputSchema.GetProperty("description").GetString());
        new PromptSchema().Check(schema);
    }

    [Fact]
    public void StrictSchema_LeavesNothingBesideAReference()
    {
        JsonElement schema = PromptJson.Schema(PromptJson.Reflected<Linked>());

        string strict = new StrictSchema().Format(schema)!;

        Assert.Contains("""{"description":"The next one.","$ref":""", schema.GetRawText(), StringComparison.Ordinal);
        Assert.Contains("""{"$ref":""", strict, StringComparison.Ordinal);
        Assert.Contains("Its name.", strict, StringComparison.Ordinal);
    }

    [Fact]
    public void Schema_CarriesTheLimitsOfAProperty_AndTheyAreChecked()
    {
        PromptSchema schemas = new();
        JsonElement schema = PromptJson.Schema(PromptJson.Reflected<Limited>());
        string good = """{"name":"abc","count":1,"share":0.5,"tags":["a"],"color":"red","size":null,"data":"AAAA"}""";

        schemas.Check(schema);
        Assert.Null(schemas.Read(schema, good).Problem);

        foreach ((string from, string to, string problem) in ((string, string, string)[])
        [
            ("abc", "a", "$.name: has to be at least 2 characters long."),
            ("abc", "abcdef", "$.name: has to be at most 5 characters long."),
            ("\"count\":1", "\"count\":11", "$.count: has to be at most 10."),
            ("0.5", "0", "$.share: has to be more than 0."),
            ("[\"a\"]", "[]", "$.tags: has to be at least 1 entries long."),
            ("red", "green", "$.color: has to be one of \"red\", \"blue\"."),
            ("\"size\":null", "\"size\":3", "$.size: has to be one of 1, 2, null.")
        ])
        {
            Assert.Equal(problem, schemas.Read(schema, good.Replace(from, to, StringComparison.Ordinal)).Problem);
        }
    }

    [Fact]
    public void StrictSchema_TellsTheLimitsInTheDescription()
    {
        string strict = new StrictSchema().Format(PromptJson.Schema(PromptJson.Reflected<Limited>()))!;

        Assert.DoesNotContain("minLength", strict, StringComparison.Ordinal);
        Assert.DoesNotContain("aximum", strict, StringComparison.Ordinal);
        Assert.Contains("Its name. (at least 2 characters, at most 5 characters)", strict, StringComparison.Ordinal);
        Assert.Contains("(more than 0, at most 1)", strict, StringComparison.Ordinal);
    }

    private sealed record Limited(
        [Description("Its name."), Length(2, 5)] string Name,
        [Range(1, 10)] int Count,
        [property: Range(0.0, 1.0, MinimumIsExclusive = true)] double Share,
        [MinLength(1)] IReadOnlyList<string> Tags,
        [AllowedValues("red", "blue")] string Color,
        [AllowedValues(1, 2)] int? Size,
        [MaxLength(3)] byte[] Data);

    [Description("How much.")]
    private enum Amount
    {
        Few,
        Many
    }

    [Description("A thing.")]
    private sealed record Described([Description("By parameter.")] string First, [property: Description("By property.")] int Second, [Description("Any value.")] JsonElement Any, Amount? Amount, List<Amount> Amounts, [Description("The next one.")] Described? Next, string Plain);

    private sealed record Linked([Description("Its name.")] string Name, [Description("The next one.")] Linked? Next);
}
