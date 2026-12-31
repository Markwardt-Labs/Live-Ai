namespace Markwardt.LiveAi;

/// <summary>
/// Reads the version of a tool, once for a command and the environment it runs in.
/// </summary>
internal interface IPromptToolVersion
{
    /// <summary>
    /// Gets the version of the tool.
    /// </summary>
    /// <param name="fresh">Whether to ask the tool again, rather than use what it said before.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The version, or <see langword="null" /> when the tool could not be asked or did not say one that can be read.</returns>
    Task<Version?> Read(bool fresh = false, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="name">The name of the tool, used in messages.</param>
/// <param name="start">Describes the process that prints the version.</param>
internal sealed class PromptToolVersion(string name, Func<ProcessStartInfo> start) : IPromptToolVersion
{
    private readonly ITurnRunner turns = new TurnRunner();

    private readonly Regex number = new(@"\d+\.\d+\.\d+", RegexOptions.CultureInvariant);

    private readonly TimeSpan wait = TimeSpan.FromSeconds(10);

    private volatile Version? known;

    /// <inheritdoc />
    public async Task<Version?> Read(bool fresh = false, CancellationToken cancellation = default)
    {
        if (!fresh && known is { } version)
        {
            return version;
        }

        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(wait);

        try
        {
            await foreach (string line in turns.Exchange(name, start(), [], true, limit.Token))
            {
                if (number.Match(line) is { Success: true } match && Version.TryParse(match.Value, out Version? found))
                {
                    return known = found;
                }
            }
        }
        catch (PromptSessionException)
        {
            // The start of the tool for the work itself says what is wrong with it.
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
        }

        return null;
    }
}
