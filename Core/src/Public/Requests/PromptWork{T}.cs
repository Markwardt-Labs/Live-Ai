namespace Markwardt.LiveAi;

/// <summary>
/// A piece of work whose answer is read into a type (see <see cref="PromptSessionExtensions" />).
/// </summary>
/// <typeparam name="T">The type of the answer.</typeparam>
public interface IPromptWork<T> : IPromptWork
{
    /// <summary>
    /// Gets the end of the work as <see cref="IPromptWork.Result" /> does, with the answer.
    /// </summary>
    new Task<PromptResult<T>> Result { get; }
}
