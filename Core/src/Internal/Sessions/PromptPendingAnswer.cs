namespace Markwardt.LiveAi;

/// <summary>
/// A request that waits for the AI to answer it.
/// </summary>
/// <param name="Id">The identifier the AI names in its answer.</param>
/// <param name="Text">The request as the AI is given it.</param>
/// <param name="Answer">Completes with the answer.</param>
internal sealed record PromptPendingAnswer(string Id, string Text, Task<string> Answer);
