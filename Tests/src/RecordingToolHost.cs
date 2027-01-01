namespace Markwardt.LiveAi.Tests;

/// <summary>
/// Starts real tool servers and keeps what each was given, so that a test can call a tool as the AI would.
/// </summary>
internal sealed class RecordingToolHost : IPromptToolHost
{
    private readonly IPromptToolHost host = new PromptToolHost();

    private readonly ConcurrentQueue<IReadOnlyList<PromptTool>> started = new();

    private readonly ConcurrentQueue<IPromptToolServer> servers = new();

    public IReadOnlyList<IPromptToolServer> Servers => [.. servers];

    public IReadOnlyList<IReadOnlyList<PromptTool>> Started => [.. started];

    public IPromptToolServer Start(IReadOnlyList<PromptTool> tools, IPromptToolCalls? calls = null)
    {
        started.Enqueue(tools);
        IPromptToolServer server = host.Start(tools, calls);
        servers.Enqueue(server);
        return server;
    }
}
