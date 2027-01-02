namespace Markwardt.LiveAi;

/// <summary>
/// A call of a tool by the AI, which everything the tool starts can be told by for as long as the call lasts. A tool that waits for other work gives up the place its prompt has on a local server, as that work may need it, and the prompt has it back before the tool answers. It is shared by all sessions, as the tool of one can ask something of another.
/// </summary>
internal sealed class ToolCallScope
{
    private static readonly AsyncLocal<ToolCallScope?> current = new();

    private static readonly AsyncLocal<ToolOrigin?> origin = new();

    /// <summary>
    /// Gets which call and background task the code that asks was started by, or <see langword="null" /> outside of a call of a tool.
    /// </summary>
    public static ToolOrigin? Origin => origin.Value;

    /// <summary>
    /// Runs a tool.
    /// </summary>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="place">The place of the prompt the call belongs to, or <see langword="null" /> for one that needs none.</param>
    /// <param name="tool">The tool.</param>
    /// <param name="cancellation">The token of the call.</param>
    /// <param name="call">Tells the identifier of the call, or <see langword="null" /> when nothing does.</param>
    /// <returns>The result of the tool.</returns>
    public static async Task<TResult> Run<TResult>(IPromptPlace? place, Func<Task<TResult>> tool, Func<string?>? call, CancellationToken cancellation = default)
    {
        origin.Value = new ToolOrigin(call, null);
        ToolCallScope scope = new(place);
        current.Value = scope;

        try
        {
            return await tool();
        }
        finally
        {
            await scope.End(cancellation);
        }
    }

    /// <summary>
    /// Notes that the code that asks waits for other work from now on. It does nothing outside of the call of a tool.
    /// </summary>
    public static void Waits()
        => current.Value?.Lend();

    /// <summary>
    /// Makes the code that asks no longer part of the call it was started by, as is work that goes on in the background.
    /// </summary>
    /// <param name="task">The identifier of the background task the work is.</param>
    public static void Leave(string task)
    {
        current.Value = null;
        origin.Value = new ToolOrigin(origin.Value?.Call, task);
    }

    private ToolCallScope(IPromptPlace? place)
        => this.place = place;

    private readonly object gate = new();

    private readonly IPromptPlace? place;

    private bool isLent;

    private bool isOver;

    // Once for the whole call: the AI does nothing before the tool has answered.
    private void Lend()
    {
        lock (gate)
        {
            if (!isLent && !isOver)
            {
                isLent = true;
                place?.Lend();
            }
        }
    }

    private async Task End(CancellationToken cancellation = default)
    {
        lock (gate)
        {
            isOver = true;
        }

        if (isLent && place is not null)
        {
            await place.Return(cancellation);
        }
    }
}
