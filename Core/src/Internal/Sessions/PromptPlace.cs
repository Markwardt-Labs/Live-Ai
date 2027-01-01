namespace Markwardt.LiveAi;

/// <summary>
/// The place of one prompt on a server.
/// </summary>
internal interface IPromptPlace : IDisposable
{
    /// <summary>
    /// Gets a task that completes when the prompt has the place.
    /// </summary>
    Task Ready { get; }

    /// <summary>
    /// Gives the place up while a tool of the prompt waits for other work. Several tools can at once.
    /// </summary>
    void Lend();

    /// <summary>
    /// Takes the place back for a tool that waits no more. Nothing is taken back while another tool still waits, as the AI goes on only when all have answered.
    /// </summary>
    /// <param name="cancellation">Ends the wait of the tool. The prompt still gets its place back.</param>
    /// <returns>A task that completes when the tool can answer.</returns>
    Task Return(CancellationToken cancellation = default);
}
