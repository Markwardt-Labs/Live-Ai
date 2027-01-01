namespace Markwardt.LiveAi;

/// <summary>
/// What came of a question whose answer is read into a type (see <see cref="PrompterExtensions" />).
/// </summary>
/// <typeparam name="T">The type of the answer.</typeparam>
public sealed record PromptResult<T> : PromptResult
{
    /// <summary>
    /// Gets the answer when <see cref="PromptResult.End" /> is <see cref="PromptEnd.Answered" />, and otherwise the default of the type. <see cref="PromptResult.Text" /> is the JSON it was read from.
    /// </summary>
    public T? Value { get; init; }
}
