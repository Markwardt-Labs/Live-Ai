namespace Markwardt.LiveAi;

/// <summary>
/// The checks of an environment before a session is made in it.
/// </summary>
internal static class PromptEnvironmentExtensions
{
    // The library reads what the tools keep in these folders, so it has to know of another one.
    private static readonly string[] folders = ["HOME", "USERPROFILE", "CLAUDE_CONFIG_DIR", "CODEX_HOME", "COPILOT_HOME"];

    extension(PromptEnvironment environment)
    {
        /// <summary>
        /// Refuses variables that cannot be set or that the library has to know of.
        /// </summary>
        /// <exception cref="PromptException">A name is blank or has an equals sign, the folder of a tool is among those of the tools, or the temporary folder among those of the commands.</exception>
        public void CheckVariables()
        {
            if (environment.ToolVariables.Keys.Concat(environment.CommandVariables.Keys).FirstOrDefault(name => string.IsNullOrWhiteSpace(name) || name.Contains('=') || name.Contains('\0')) is { } wrong)
            {
                throw PromptException.BadSetup($"'{wrong}' is not the name of an environment variable.");
            }

            if (environment.ToolVariables.Keys.FirstOrDefault(name => folders.Contains(name, StringComparer.OrdinalIgnoreCase)) is { } folder)
            {
                throw PromptException.BadSetup($"The variable {folder} decides where a tool keeps its state, which is set with the account of a setup or the configuration folders of the environment.");
            }

            if (environment.CommandVariables.Keys.Contains("LIVEAI_TEMP", StringComparer.OrdinalIgnoreCase))
            {
                throw PromptException.BadSetup("The variable LIVEAI_TEMP is the library's own.");
            }
        }

        /// <summary>
        /// Gives how many prompts run at once on a local server.
        /// </summary>
        /// <param name="server">The address of the server, or <see langword="null" /> for none.</param>
        /// <returns>The smallest number given for its host and port, which are what share the places, or else the general one.</returns>
        public int PromptsOn(Uri? server)
            => environment.LocalServerPrompts.Where(other => other.Key.Authority == server?.Authority).Select(other => (int?)other.Value).Min() ?? environment.LocalPrompts;

        /// <summary>
        /// Refuses an image generation setup that cannot be used by a session that may use it.
        /// </summary>
        /// <param name="allowed">Whether the session allows image generation.</param>
        /// <param name="own">The setup of the session itself, used in place of the environment's, or <see langword="null" />.</param>
        /// <exception cref="PromptException">The setup is not valid.</exception>
        public void CheckImages(bool allowed, PromptImageSetup? own = null)
        {
            if (allowed)
            {
                (own ?? environment.ImageGeneration)?.Validate();
            }
        }
    }
}
