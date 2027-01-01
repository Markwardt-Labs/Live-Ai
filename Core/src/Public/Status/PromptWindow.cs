namespace Markwardt.LiveAi;

/// <summary>
/// One limit of a subscription: how much of a rolling window of time is used.
/// </summary>
public sealed record PromptWindow
{
    /// <summary>
    /// Gets what the window is called, for display: <c>Session</c>, <c>Week</c> or <c>Week (Opus)</c> for Claude Code, and its length (<c>Week</c>, <c>5 hours</c>) for Codex, followed by <see cref="Scope" /> in brackets where it has one. It is not a stable key: the windows of a plan can change.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets how much of the limit is used, from 0 (none) to 1 (all of it), so 0.5 is half.
    /// </summary>
    public required double Used { get; init; }

    /// <summary>
    /// Gets the length of the window. Codex reports it; for Claude Code it is the length of its session (five hours) or week (seven days), and <see langword="null" /> for a kind of window it does not know.
    /// </summary>
    public TimeSpan? Length { get; init; }

    /// <summary>
    /// Gets when the numbers of the window were read, which is the moment the pace of the window is worked out for: a list that is a few minutes old describes the window as it was then.
    /// </summary>
    public required DateTimeOffset ReadAt { get; init; }

    /// <summary>
    /// Gets when the window resets, or <see langword="null" /> when the tool did not report it in a form that could be read.
    /// </summary>
    public DateTimeOffset? ResetsAt { get; init; }

    /// <summary>
    /// Gets what the limit is limited to, as the tool names it: one model (<c>Fable</c>, <c>GPT-5.3-Codex-Spark</c>) or another part of the plan. It is <see langword="null" /> for a limit on all use of the subscription.
    /// </summary>
    public string? Scope { get; init; }
}

/// <summary>
/// What can be worked out from a <see cref="PromptWindow" />.
/// </summary>
public static class PromptWindowExtensions
{
    private static readonly Regex words = new(@"[a-z]+|\d+[a-z]*", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    extension(PromptWindow window)
    {
        /// <summary>
        /// Gets how fast the window was being used when it was read (<see cref="PromptWindow.ReadAt" />): the share of the limit used divided by the share of the window that had passed. 1 is exactly the pace that uses all of the limit when the window resets, 2 is twice as fast (the limit would be gone in the first half), and 0.5 is half as fast. A read after the window reset counts as the end of the window. It is <see langword="null" /> when the length or the reset time is not known or the window had not started when it was read, since nothing can be said about its pace.
        /// </summary>
        public double? Pace
        {
            get
            {
                if (window.ResetsAt is not { } resets || window.Length is not { } length || length <= TimeSpan.Zero)
                {
                    return null;
                }

                double passed = Math.Min((window.ReadAt - (resets - length)) / length, 1);
                return passed <= 0 ? null : window.Used / passed;
            }
        }

        /// <summary>
        /// Tells whether the use of a model counts towards the limit: always for a limit on all use, and otherwise when <see cref="PromptWindow.Scope" /> names the model. A scope without a version, such as <c>Opus</c>, covers every version of it, and one with a version only that model and its dated releases. A scope that is another part of the plan covers no model.
        /// </summary>
        /// <param name="model">The model, by its identifier or name, such as <see cref="PromptModelResolution.ModelId" /> or <see cref="PromptModelChoice.Name" />.</param>
        /// <returns>Whether it does.</returns>
        /// <exception cref="ArgumentException">The model is blank.</exception>
        public bool Covers(string model)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(model);

            if (window.Scope is not { } scope)
            {
                return true;
            }

            string[] asked = Words(model);
            string[] named = Words(scope);

            // Claude Code's text calls the limit on one model "Sonnet only".
            if (named is [.., "only"])
            {
                named = named[..^1];
            }

            int start = named.Length == 0 ? -1 : Enumerable.Range(0, Math.Max(asked.Length - named.Length + 1, 0)).FirstOrDefault(index => asked.AsSpan(index, named.Length).SequenceEqual(named), -1);
            return start >= 0 && (!named.Any(word => char.IsAsciiDigit(word[0])) || asked.Skip(start + named.Length).All(word => char.IsAsciiDigit(word[0])));
        }
    }

    private static string[] Words(string text)
        => [.. words.Matches(text).Select(word => word.Value.ToLowerInvariant())];
}
