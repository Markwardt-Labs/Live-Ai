namespace Markwardt.LiveAi.Tests;

/// <summary>
/// A search of an application's own that finds the same page whatever it is asked.
/// </summary>
internal sealed class RecordingSearch : IPromptSearch
{
    public List<string> Queries { get; } = [];

    public Task<IReadOnlyList<PromptSearchResult>> Search(string query, CancellationToken cancellation = default)
    {
        Queries.Add(query);
        return Task.FromResult<IReadOnlyList<PromptSearchResult>>([new PromptSearchResult { Title = "Found", Address = "https://found.test/", Snippet = "it" }]);
    }
}
