namespace Markwardt.LiveAi.Tests;

/// <summary>
/// Calls the tools a session was given as the AI would.
/// </summary>
internal static class ToolCallExtensions
{
    extension(IReadOnlyList<PromptTool> tools)
    {
        /// <summary>
        /// Calls one of the tools.
        /// </summary>
        /// <param name="name">The name of the tool.</param>
        /// <param name="arguments">Its arguments, which are written as JSON.</param>
        /// <returns>The result.</returns>
        public async Task<string> Call(string name, object arguments)
        {
            using JsonDocument input = JsonDocument.Parse(JsonSerializer.Serialize(arguments));
            return (await tools.Single(tool => tool.Name == name).Handler(new PromptToolCall { Arguments = input.RootElement }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30))).Text;
        }
    }
}
