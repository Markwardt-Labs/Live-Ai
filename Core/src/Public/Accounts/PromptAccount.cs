namespace Markwardt.LiveAi;

/// <summary>
/// The account a tool is signed in with.
/// </summary>
public sealed record PromptAccount
{
    /// <summary>
    /// Gets what the account is called: the mail address for Claude Code and Codex, the login for GitHub Copilot. It is <see langword="null" /> when the tool does not say.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Gets the plan, in the tool's own word for it (<c>max</c>, <c>plus</c>, <c>individual</c>), or <see langword="null" /> when the tool does not say.
    /// </summary>
    public string? Plan { get; init; }
}
