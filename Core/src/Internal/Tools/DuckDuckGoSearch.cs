namespace Markwardt.LiveAi;

/// <summary>
/// Searches the web by reading the HTML page of DuckDuckGo. It spaces its requests and stops for a while when it is turned away.
/// </summary>
/// <param name="http">Sends the requests.</param>
/// <param name="time">The clock the spacing runs on, or <see langword="null" /> for the system's.</param>
internal sealed class DuckDuckGoSearch(HttpClient http, TimeProvider? time = null) : IPromptSearch
{
    private readonly TimeProvider clock = time ?? TimeProvider.System;

    private readonly SemaphoreSlim searching = new(1, 1);

    private readonly TimeSpan searchSpacing = TimeSpan.FromSeconds(2);

    private readonly TimeSpan searchCooldown = TimeSpan.FromMinutes(1);

    private readonly Regex searchEntries = new(@"<(a|div|td)\b([^>]*\bclass=""[^""]*\bresult__(a|snippet)\b[^""]*""[^>]*)>(.*?)</\1\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(2));

    private readonly Regex hrefAttribute = new(@"\bhref=""([^""]*)""", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(2));

    private readonly Regex htmlTags = new(@"<[^>]+>", RegexOptions.Compiled, TimeSpan.FromSeconds(2));

    private DateTimeOffset lastSearch = DateTimeOffset.MinValue;

    private DateTimeOffset turnedAwayUntil = DateTimeOffset.MinValue;

    /// <inheritdoc />
    public async Task<IReadOnlyList<PromptSearchResult>> Search(string query, CancellationToken cancellation = default)
    {
        await searching.WaitAsync(cancellation);

        try
        {
            DateTimeOffset now = clock.GetUtcNow();

            if (now < turnedAwayUntil)
            {
                throw new InvalidOperationException($"DuckDuckGo turned the search away a moment ago. Try again in {Math.Ceiling((turnedAwayUntil - now).TotalSeconds)} seconds, or go on without searching.");
            }

            if (lastSearch + searchSpacing - now is { Ticks: > 0 } wait)
            {
                await Task.Delay(wait, clock, cancellation);
            }

            lastSearch = clock.GetUtcNow();
            string page = await RequestSearch(query, cancellation);
            IReadOnlyList<PromptSearchResult> results = ReadResults(page);
            return results.Count == 0 && page.Contains("anomaly", StringComparison.OrdinalIgnoreCase) ? throw TurnedAway() : results;
        }
        catch (Exception exception) when ((exception is HttpRequestException or TaskCanceledException or RegexMatchTimeoutException) && !cancellation.IsCancellationRequested)
        {
            throw new InvalidOperationException($"The search could not be read: {exception.Message}");
        }
        finally
        {
            searching.Release();
        }
    }

    private async Task<string> RequestSearch(string query, CancellationToken cancellation)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, "https://html.duckduckgo.com/html/") { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["q"] = query }) };
        request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (compatible; LiveAi)");
        request.Headers.AcceptLanguage.ParseAdd("en");
        using HttpResponseMessage response = await http.SendAsync(request, cancellation);

        if (response.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            throw TurnedAway();
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"The search answered {(int)response.StatusCode} {response.ReasonPhrase}.");
        }

        return await response.Content.ReadAsStringAsync(cancellation);
    }

    private InvalidOperationException TurnedAway()
    {
        turnedAwayUntil = clock.GetUtcNow() + searchCooldown;
        return new InvalidOperationException($"DuckDuckGo turned the search away (too many searches, or it took them for a bot). Searching is paused for {(int)searchCooldown.TotalSeconds} seconds; go on without searching or try again later.");
    }

    private IReadOnlyList<PromptSearchResult> ReadResults(string page)
    {
        List<PromptSearchResult> results = [];
        bool open = false;

        foreach (Match entry in searchEntries.Matches(page))
        {
            string text = Plain(entry.Groups[4].Value);

            if (entry.Groups[3].Value.Equals("a", StringComparison.OrdinalIgnoreCase))
            {
                string? url = hrefAttribute.Match(entry.Groups[2].Value) is { Success: true } href ? ResultAddress(WebUtility.HtmlDecode(href.Groups[1].Value)) : null;
                open = url is not null && text.Length > 0;

                if (open)
                {
                    results.Add(new PromptSearchResult { Title = text, Address = url! });
                }
            }
            else if (open && results[^1].Snippet.Length == 0)
            {
                results[^1] = results[^1] with { Snippet = text };
            }
        }

        return results;
    }

    private string? ResultAddress(string href)
    {
        string address = href.StartsWith("//", StringComparison.Ordinal) ? "https:" + href : href;

        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https"))
        {
            return null;
        }

        if (!uri.Host.EndsWith("duckduckgo.com", StringComparison.OrdinalIgnoreCase))
        {
            return uri.ToString();
        }

        string? target = uri.AbsolutePath == "/l/" ? uri.Query.TrimStart('?').Split('&').FirstOrDefault(part => part.StartsWith("uddg=", StringComparison.Ordinal)) : null;
        return target is not null && Uri.TryCreate(Uri.UnescapeDataString(target[5..]), UriKind.Absolute, out Uri? destination) && destination.Scheme is "http" or "https" ? destination.ToString() : null;
    }

    private string Plain(string html)
        => Regex.Replace(WebUtility.HtmlDecode(htmlTags.Replace(html, string.Empty)), @"\s+", " ", RegexOptions.None, TimeSpan.FromSeconds(2)).Trim();
}
