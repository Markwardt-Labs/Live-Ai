namespace Markwardt.LiveAi;

/// <summary>
/// An <see cref="IToolDialog" /> with <c>copilot --headless --stdio</c>.
/// </summary>
/// <param name="process">The started tool, whose streams are redirected.</param>
internal sealed class CopilotDialog(Process process) : IToolDialog
{
    private readonly Task<string> errors = process.StandardError.ReadTail();

    private readonly ICopilotConnection connection = new CopilotConnection(process.StandardInput.BaseStream, process.StandardOutput.BaseStream);

    private int ended;

    /// <inheritdoc />
    public Task<JsonElement> Request(string method, JsonObject? parameters = null, CancellationToken cancellation = default)
        => connection.Request(method, parameters ?? [], null, cancellation);

    /// <inheritdoc />
    public Task<JsonElement?> Next(CancellationToken cancellation = default)
        => connection.Next(cancellation);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref ended, 1) == 0)
        {
            await process.Finish();
            await errors.ReadEnding();
        }
    }
}
