namespace Markwardt.LiveAi;

/// <summary>
/// A web search of the application's own, which the AI of a session searches through instead of its tool's (see <see cref="IPromptSessionTransientConfiguration.Search" />).
/// </summary>
public interface IPromptSearch
{
    /// <summary>
    /// Searches the web. An exception reaches the AI as the error of its search.
    /// </summary>
    /// <param name="query">What to search for.</param>
    /// <param name="cancellation">Cancels the search.</param>
    /// <returns>The results, the best first.</returns>
    Task<IReadOnlyList<PromptSearchResult>> Search(string query, CancellationToken cancellation = default);
}
