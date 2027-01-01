namespace Markwardt.LiveAi;

/// <summary>
/// The provider a session runs on now, and the model that was chosen there.
/// </summary>
internal interface IPromptProviderRoute
{
    /// <summary>
    /// Gets what prompts are run with. A caller that needs more than one part of it reads it once.
    /// </summary>
    PromptRoute Current { get; }

    /// <summary>
    /// Runs the session on another route from now, for which the model is chosen again.
    /// </summary>
    /// <param name="next">The route.</param>
    void Replace(PromptRoute next);

    /// <summary>
    /// Chooses the model for the next prompt, for whoever holds the turn of the session.
    /// </summary>
    /// <param name="request">What is asked for.</param>
    /// <param name="cancellation">Cancels the choice.</param>
    /// <returns>The choice, with only the notes the last one did not have, or <see langword="null" /> when the last one still holds.</returns>
    /// <exception cref="PromptException">The provider offers no usable model.</exception>
    Task<PromptModelSelection?> Select(PromptModelRequest request, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="route">The route to begin with.</param>
/// <param name="time">The clock that ages the choice of a model.</param>
internal sealed class PromptProviderRoute(PromptRoute route, TimeProvider time) : IPromptProviderRoute
{
    private readonly object gate = new();

    private readonly TimeSpan lifetime = TimeSpan.FromHours(1);

    private PromptRoute current = route;

    private (PromptModelRequest Request, DateTimeOffset Time)? selected;

    private IReadOnlyList<string> said = [];

    /// <inheritdoc />
    public PromptRoute Current
    {
        get
        {
            lock (gate)
            {
                return current;
            }
        }
    }

    /// <inheritdoc />
    public void Replace(PromptRoute next)
    {
        lock (gate)
        {
            current = next;
            selected = null;
            said = [];
        }
    }

    /// <inheritdoc />
    public async Task<PromptModelSelection?> Select(PromptModelRequest request, CancellationToken cancellation = default)
    {
        PromptRoute asked;

        lock (gate)
        {
            // The latest version of a model asked for by name can move while the session is open, so that choice is made again now and then.
            if (selected is { } made && made.Request == request && (request.Model.Name is null || time.GetUtcNow() - made.Time < lifetime))
            {
                return null;
            }

            asked = current;
        }

        PromptModelSelection selection = await asked.Service.Select(request, asked.ApiKey, cancellation);

        lock (gate)
        {
            IReadOnlyList<string> notes = [.. selection.Notes.Except(said)];
            selected = (request, time.GetUtcNow());
            said = selection.Notes;
            return selection with { Notes = notes };
        }
    }
}
