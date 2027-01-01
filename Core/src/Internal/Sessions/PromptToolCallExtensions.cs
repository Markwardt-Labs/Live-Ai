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

            string query = call.Input.ValueKind == JsonValueKind.Object && call.Input.TryGetProperty("query", out JsonElement found) && found.ValueKind == JsonValueKind.String ? found.GetString()! : string.Empty;
            return call with { Input = JsonElement.Parse(new JsonObject { ["query"] = query }.ToJsonString()) };
        }
    }

    extension(JsonElement given)
    {
        /// <summary>
        /// Takes what a tool says a call was given as the input of the call, which stays valid when what it was read from does not.
        /// </summary>
        /// <returns>The input, which is an empty object where the tool gave none.</returns>
        public JsonElement AsInput()
            => given.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? JsonElement.Parse("{}") : given.Clone();
    }
}
