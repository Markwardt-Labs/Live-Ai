namespace Markwardt.LiveAi.Tests;

/// <summary>
/// Starts real tool servers and keeps what each was given, so that a test can call a tool as the AI would.
/// </summary>
internal sealed class RecordingToolHost : IPromptToolHost
{
    private readonly IPromptToolHost host = new PromptToolHost();

    private readonly ConcurrentQueue<IReadOnlyList<PromptTool>> started = new();

    public IReadOnlyList<IReadOnlyList<PromptTool>> Started => [.. started];

    public IPromptToolServer Start(IReadOnlyList<PromptTool> tools)
    {
        started.Enqueue(tools);
        return host.Start(tools);
    }
}
