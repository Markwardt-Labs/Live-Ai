namespace Markwardt.LiveAi;

/// <summary>
/// The provider's side of a sign-in: what the person has to do, and the tool that waits for it. Disposing it ends the tool, and the sign-in with it unless that has completed.
/// </summary>
internal interface ISignInFlow : IAsyncDisposable
{
    /// <summary>
    /// Gets the address to open.
    /// </summary>
    Uri Address { get; }

    /// <summary>
    /// Gets the code to enter there, or <see langword="null" />.
    /// </summary>
    string? Code { get; }

    /// <summary>
    /// Gets a value indicating whether a code has to be brought back from there.
    /// </summary>
    bool NeedsCode { get; }

    /// <summary>
    /// Gets how long the person has.
    /// </summary>
    TimeSpan Lifetime { get; }

    /// <summary>
    /// Waits until the account is signed in.
    /// </summary>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>A task that completes once it is.</returns>
    /// <exception cref="PromptException">The sign-in failed.</exception>
    Task Wait(CancellationToken cancellation = default);

    /// <summary>
    /// Hands over the code that was brought back.
    /// </summary>
    /// <param name="code">The code.</param>
    /// <param name="cancellation">Cancels handing it over.</param>
    /// <returns>A task that completes once the tool has it.</returns>
    Task Enter(string code, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="dialog">The tool, which the flow ends.</param>
internal sealed class SignInFlow(IToolDialog dialog) : ISignInFlow
{
    private readonly TimeSpan patience = TimeSpan.FromSeconds(3);

    private bool done;

    /// <inheritdoc />
    public required Uri Address { get; init; }

    /// <inheritdoc />
    public string? Code { get; init; }

    /// <inheritdoc />
    public bool NeedsCode => Taken is not null;

    /// <inheritdoc />
    public TimeSpan Lifetime { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Gets what waits for the end.
    /// </summary>
    public required Func<CancellationToken, Task> Ended { get; init; }

    /// <summary>
    /// Gets what hands over a code, or <see langword="null" /> when none is brought back.
    /// </summary>
    public Func<string, CancellationToken, Task>? Taken { get; init; }

    /// <summary>
    /// Gets what tells the tool to give up, or <see langword="null" /> when ending it is enough.
    /// </summary>
    public Func<CancellationToken, Task>? GivenUp { get; init; }

    /// <inheritdoc />
    public async Task Wait(CancellationToken cancellation = default)
    {
        await Ended(cancellation);
        done = true;
    }

    /// <inheritdoc />
    public Task Enter(string code, CancellationToken cancellation = default)
        => Taken is null ? throw new InvalidOperationException("This sign-in takes no code.") : Taken(code, cancellation);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (!done && GivenUp is not null)
        {
            using CancellationTokenSource limit = new(patience);

            try
            {
                await GivenUp(limit.Token);
            }
            catch (Exception exception) when (exception is PromptException or OperationCanceledException)
            {
                // It ends with the tool.
            }
        }

        await dialog.DisposeAsync();
    }
}
