namespace Markwardt.LiveAi;

/// <summary>
/// Extends <see cref="PromptModel" /> with what is shown of it.
/// </summary>
internal static class PromptModelExtensions
{
    extension(PromptModel model)
    {
        /// <summary>
        /// Describes a session that runs on the model.
        /// </summary>
        /// <param name="provider">The provider.</param>
        /// <param name="settings">The values of the settings of the model, by their identifiers.</param>
        /// <returns>The description.</returns>
        public PromptRunning Running(PromptProvider provider, IReadOnlyDictionary<string, string> settings)
        {
            string? effort = model.EffortSetting()?.Id;

            return new PromptRunning
            {
                Provider = provider,
                ModelId = model.Id,
                ModelName = string.IsNullOrWhiteSpace(model.Name) ? model.Id : model.Name,
                Effort = effort is null ? null : settings.GetValueOrDefault(effort),
                Settings = settings.Where(setting => setting.Key != effort).ToDictionary(StringComparer.Ordinal).AsReadOnly()
            };
        }
    }

    extension(string text)
    {
        /// <summary>
        /// Writes a name for reading.
        /// </summary>
        /// <returns>The name with its first letter in upper case.</returns>
        public string Capitalized()
            => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
    }
}
