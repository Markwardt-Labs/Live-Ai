namespace Markwardt.LiveAi;

/// <summary>
/// Extends <see cref="PromptToolCallEvent" /> with what makes calls read the same for every provider.
/// </summary>
internal static class PromptToolCallEventExtensions
{
    extension(PromptToolCallEvent call)
    {
        /// <summary>
        /// Gives a call of a web search the input every search has, which is only what was searched for.
        /// </summary>
        /// <returns>The call with that input, or the call itself when it is of another tool.</returns>
        public PromptToolCallEvent Unified()
        {
            if (call is not { Server: "liveai", Name: "search_web" })
            {
                return call;
            }

            try
            {
                using JsonDocument input = JsonDocument.Parse(call.Input);
                string query = input.RootElement.ValueKind == JsonValueKind.Object && input.RootElement.TryGetProperty("query", out JsonElement found) && found.ValueKind == JsonValueKind.String ? found.GetString()! : string.Empty;
                return call with { Input = new JsonObject { ["query"] = query }.ToJsonString() };
            }
            catch (JsonException)
            {
                return call;
            }
        }
    }
}
