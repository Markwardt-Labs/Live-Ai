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

    /// <summary>
    /// Gets the tools offered last, which a server that was kept was given in place of those it started with.
    /// </summary>
    public IReadOnlyList<PromptTool> Offered { get; private set; } = [];

    public IPromptToolServer Start(IReadOnlyList<PromptTool> tools, IPromptToolCalls? calls = null)
    {
        started.Enqueue(tools);
        Offered = tools;
        IPromptToolServer server = new Server(host.Start(tools, calls), replaced => Offered = replaced);
        servers.Enqueue(server);
        return server;
    }

    private sealed class Server(IPromptToolServer server, Action<IReadOnlyList<PromptTool>> replaced) : IPromptToolServer
    {
        public ToolEndpoint Endpoint => server.Endpoint;

        public void Interrupt()
            => server.Interrupt();

        public Task Finish()
            => server.Finish();

        public void Replace(IReadOnlyList<PromptTool> tools)
        {
            replaced(tools);
            server.Replace(tools);
        }

        public ValueTask DisposeAsync()
            => server.DisposeAsync();
    }
}
