namespace Markwardt.LiveAi;

/// <summary>
/// Compares the setup a caller gives with what a stored session has.
/// </summary>
internal static class SetupComparison
{
    extension(PromptSetup setup)
    {
        /// <summary>
        /// Tells whether two setups are stored the same, which leaves out the workspace.
        /// </summary>
        /// <param name="other">The other setup.</param>
        /// <returns>Whether they are.</returns>
        public bool IsStoredAs(PromptSetup other)
            => JsonNode.DeepEquals(JsonSerializer.SerializeToNode(setup, SessionJson.Stored.PromptSetup), JsonSerializer.SerializeToNode(other, SessionJson.Stored.PromptSetup));

        /// <summary>
        /// Gives the workspace of the setup when it is another than the folder a session works in.
        /// </summary>
        /// <param name="folder">The full path of the folder.</param>
        /// <returns>The full path of the workspace, or <see langword="null" /> when the setup names none or this one.</returns>
        /// <exception cref="PromptException">The workspace is another and does not exist.</exception>
        public string? WorkspaceOtherThan(string folder)
        {
            if (setup.WorkspacePath is not { } given)
            {
                return null;
            }

            string workspace = Path.GetFullPath(given);

            if (string.Equals(Path.TrimEndingDirectorySeparator(workspace), Path.TrimEndingDirectorySeparator(folder), OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return Directory.Exists(workspace) ? workspace : throw PromptException.NoWorkspace(given);
        }
    }
}
