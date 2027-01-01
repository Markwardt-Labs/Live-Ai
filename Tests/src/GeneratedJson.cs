namespace Markwardt.LiveAi.Tests;

/// <summary>
/// What an application generates for its own types, with options that differ from the library's.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(Answer))]
[JsonSerializable(typeof(Question))]
[JsonSerializable(typeof(Level?))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(string))]
internal sealed partial class GeneratedJson : JsonSerializerContext
{
}
