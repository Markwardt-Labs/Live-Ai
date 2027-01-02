namespace Markwardt.LiveAi;

/// <summary>
/// One call of a <see cref="PromptTool" />, as its handler gets it.
/// </summary>
public sealed record PromptToolCall
{
    /// <summary>
    /// Gets the arguments the AI gave, an object that follows <see cref="PromptTool.InputSchema" />.
    /// </summary>
    public required JsonElement Arguments { get; init; }

    /// <summary>
    /// Gets what takes text the tool puts out while it runs, for whoever watches the session: it is reported as <see cref="PromptToolOutputEvent" />s at once, and the AI is not given it. It can be used from any thread, and what is reported after the call ended is dropped.
    /// </summary>
    public IProgress<string> Output { get; init; } = new SilentOutput();

    /// <summary>
    /// Gets what tells the identifier the provider's tool gave the call, which can arrive while the call runs.
    /// </summary>
    internal Func<string?>? CallId { get; init; }

    private sealed class SilentOutput : IProgress<string>
    {
        public void Report(string value)
        {
        }
    }
}
