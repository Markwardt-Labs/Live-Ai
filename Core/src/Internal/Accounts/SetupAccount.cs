namespace Markwardt.LiveAi;

/// <summary>
/// Compares the accounts of setups.
/// </summary>
internal static class SetupAccount
{
    extension(PromptSetup? setup)
    {
        /// <summary>
        /// Gets the folder of the account the setup names, or <see langword="null" /> for the machine's own or none.
        /// </summary>
        public string? AccountFolder => setup switch { ClaudeSetup claude => claude.Account, CodexSetup codex => codex.Account, CopilotSetup copilot => copilot.Account, _ => null };

        /// <summary>
        /// Tells whether two setups of one provider are for the same account, so that a conversation of one is there for the other.
        /// </summary>
        /// <param name="other">The other setup.</param>
        /// <returns>Whether they are.</returns>
        public bool HasAccountOf(PromptSetup? other)
            => setup.AccountFolder == other.AccountFolder;
    }
}
