namespace Markwardt.LiveAi;

/// <summary>
/// Writes and reads what goes between the library and the program that works on files elsewhere.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, UseStringEnumConverter = true)]
[JsonSerializable(typeof(FileGreeting))]
[JsonSerializable(typeof(FileRequest))]
[JsonSerializable(typeof(FileAnswer))]
internal sealed partial class FileJson : JsonSerializerContext;
