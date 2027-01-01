namespace Markwardt.LiveAi.Tests.Unit;

public sealed class SessionJsonTests
{
    private readonly SessionJson json = SessionJson.Stored;

    // Each enumeration names its converter, which is easily forgotten for a new one.
    [Fact]
    public void EveryEnumerationOfAStoredSession_IsWrittenAsText()
    {
        HashSet<Type> seen = [];
        List<Type> numbers = [];

        void Look(Type type)
        {
            if (!seen.Add(type) || json.Options.TryGetTypeInfo(type, out JsonTypeInfo? info) is false || info is null)
            {
                return;
            }

            if (type.IsEnum && JsonSerializer.SerializeToElement(Enum.GetValues(type).GetValue(0), info).ValueKind != JsonValueKind.String)
            {
                numbers.Add(type);
            }

            IEnumerable<Type?> inner = [Nullable.GetUnderlyingType(type), info.ElementType, .. info.Properties.Select(property => property.PropertyType), .. info.PolymorphismOptions?.DerivedTypes.Select(derived => derived.DerivedType) ?? []];

            foreach (Type next in inner.OfType<Type>())
            {
                Look(next);
            }
        }

        Look(typeof(PromptSessionLink));

        Assert.Empty(numbers);
        Assert.Contains(typeof(PromptProvider), seen);
        Assert.Contains(typeof(LocalSetup), seen);
    }

    [Fact]
    public void WhatAStoredSessionLacks_HasTheValueOfANewOne()
    {
        PromptSessionLink expected = new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111111"), LastLoaded = TestModels.Loaded, Provider = PromptProvider.Codex, WorkingFolder = "/work" };
        JsonObject written = json.Write(expected);

        foreach (string name in written.Select(entry => entry.Key).Except(["id", "lastLoaded", "provider", "workingFolder"]).ToArray())
        {
            written.Remove(name);
        }

        Assert.Equal(expected, json.Read(written));
    }

    [Theory]
    [InlineData("id")]
    [InlineData("provider")]
    [InlineData("workingFolder")]
    public void WhatAStoredSessionHasToHave_IsMissed(string name)
    {
        JsonObject written = json.Write(new PromptSessionLink { Id = Guid.NewGuid(), LastLoaded = TestModels.Loaded, Provider = PromptProvider.Codex, WorkingFolder = "/work" });
        written.Remove(name);

        Assert.Throws<JsonException>(() => json.Read(written));
    }
}
