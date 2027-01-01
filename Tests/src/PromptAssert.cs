namespace Markwardt.LiveAi.Tests;

/// <summary>
/// Checks what the library reports.
/// </summary>
internal static class PromptAssert
{
    /// <summary>
    /// Checks that something fails with a kind of failure.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <param name="work">What fails.</param>
    /// <param name="code">The code of the failure, or <see langword="null" /> to take any.</param>
    /// <returns>The exception.</returns>
    public static async Task<PromptException> Fails(PromptFailureKind kind, Func<Task> work, string? code = null)
        => Check(kind, await Assert.ThrowsAsync<PromptException>(work), code);

    /// <summary>
    /// Checks that something fails at once with a kind of failure.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <param name="work">What fails.</param>
    /// <param name="code">The code of the failure, or <see langword="null" /> to take any.</param>
    /// <returns>The exception.</returns>
    public static PromptException Refuses(PromptFailureKind kind, Action work, string? code = null)
        => Check(kind, Assert.Throws<PromptException>(work), code);

    private static PromptException Check(PromptFailureKind kind, PromptException exception, string? code)
    {
        Assert.Equal(kind, exception.Failure.Kind);
        Assert.Equal(exception.Failure.Message, exception.Message);

        if (code is not null)
        {
            Assert.Equal(code, exception.Failure.Code);
        }

        return exception;
    }

    /// <summary>
    /// Waits until something has happened, and fails when it has not in half a minute.
    /// </summary>
    /// <param name="condition">Tells whether it has.</param>
    public static async Task Eventually(Func<bool> condition)
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));

        while (!condition())
        {
            Assert.False(limit.IsCancellationRequested, "What the test waits for did not happen.");
            await Task.Delay(20);
        }
    }
}
