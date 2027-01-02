namespace Markwardt.LiveAi;

/// <summary>
/// Reads the answer of a result into a type.
/// </summary>
internal static class PromptResultReading
{
    extension(PromptResult result)
    {
        /// <summary>
        /// Gives the result with its answer.
        /// </summary>
        /// <typeparam name="T">The type of the answer.</typeparam>
        /// <param name="type">How the answer is read.</param>
        /// <param name="isWrapped">Whether the answer is in an object with one property.</param>
        /// <returns>The result, which has failed as <see cref="PromptFailureKind.InvalidOutput" /> when the answer is not of the type.</returns>
        public PromptResult<T> Read<T>(JsonTypeInfo<T> type, bool isWrapped)
        {
            PromptResult<T> typed = new() { End = result.End, Text = result.Text, LastMessage = result.LastMessage, Usage = result.Usage, Failure = result.Failure };

            if (result.End is not (PromptEnd.Answered or PromptEnd.Empty))
            {
                return typed;
            }

            try
            {
                return typed with { Value = PromptJson.Deserialize(result.Text.Length > 0 ? [result.Text] : [], isWrapped, type) };
            }
            catch (PromptException exception)
            {
                return typed with { End = PromptEnd.Failed, Failure = exception.Failure };
            }
        }
    }
}
