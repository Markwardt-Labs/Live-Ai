namespace Markwardt.LiveAi;

/// <summary>
/// Text as the AI is shown it.
/// </summary>
internal static class TextExtensions
{
    extension(string text)
    {
        /// <summary>
        /// Cuts a text that is longer than a length and says how much is missing.
        /// </summary>
        /// <param name="length">The most characters to keep.</param>
        /// <returns>The text.</returns>
        public string Shortened(int length)
            => text.Length > length ? $"{text[..length]}... ({text.Length - length} more characters)" : text;
    }
}
