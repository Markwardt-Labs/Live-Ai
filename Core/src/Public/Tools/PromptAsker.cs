namespace Markwardt.LiveAi;

/// <summary>
/// Answers a question the AI puts to the user in the middle of its work (see <see cref="IPromptSessionTransientConfiguration.Asker" />).
/// </summary>
/// <param name="question">What the AI asks.</param>
/// <param name="cancellation">Cancels the wait, for example when the session is disposed.</param>
/// <returns>The reply; <see langword="null" /> counts as an empty one, which only fits a question that lets nothing be chosen or has no options.</returns>
public delegate Task<PromptAnswer> PromptAsker(PromptQuestion question, CancellationToken cancellation = default);
