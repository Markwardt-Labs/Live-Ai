namespace Markwardt.LiveAi.Tests;

/// <summary>
/// Calls the handler of a tool as a server would, without the checks.
/// </summary>
internal static class PromptToolTestExtensions
{
    extension(PromptTool tool)
    {
        public async Task<string> Run(JsonElement arguments, CancellationToken cancellation = default)
            => (await tool.Handler(new PromptToolCall { Arguments = arguments }, cancellation)).Text;
    }
}
