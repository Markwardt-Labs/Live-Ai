namespace Markwardt.LiveAi;

/// <summary>
/// Lists the image models of the OpenAI API, or a server that copies it, and knows what each can do.
/// </summary>
internal interface IOpenAiImageCatalog
{
    /// <summary>
    /// Finds what a model can do beyond a prompt, a size and a quality.
    /// </summary>
    /// <param name="model">The name of the model.</param>
    /// <returns>The features.</returns>
    PromptImageFeatures GetFeatures(string model);

    /// <summary>
    /// Finds the model that is used for a capability no model was named for: the newest of its kind that can make transparent backgrounds.
    /// </summary>
    /// <param name="offered">The models the service offers, or <see langword="null" /> when they are not known.</param>
    /// <param name="capability">The capability.</param>
    /// <returns>The name of the model, which is a fixed one when none of those offered fits.</returns>
    string Choose(IReadOnlyList<PromptImageModel>? offered, PromptImageCapability capability);

    /// <summary>
    /// Makes the exception for an error answer.
    /// </summary>
    /// <param name="text">The body of the answer.</param>
    /// <param name="response">The answer.</param>
    /// <returns>The exception, with the message the service gave, in which the API key is left out, or a description of the status.</returns>
    PromptException Refusal(string text, HttpResponseMessage response);

    /// <summary>
    /// Lists the models the service offers that make images, in the order of their names.
    /// </summary>
    /// <param name="cancellation">Cancels the listing.</param>
    /// <returns>The models.</returns>
    /// <exception cref="PromptException">The service refused, could not be reached or answered something unreadable.</exception>
    Task<IReadOnlyList<PromptImageModel>> List(CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="apiKey">The API key.</param>
/// <param name="baseUrl">The address of the API with its version path.</param>
/// <param name="http">Sends the requests, and is not disposed by the catalog.</param>
internal sealed class OpenAiImageCatalog(string apiKey, Uri baseUrl, HttpClient http) : IOpenAiImageCatalog
{
    private readonly string endpoint = baseUrl.ToString().TrimEnd('/') + "/models";

    private readonly string[] prefixes = ["gpt-image", "chatgpt-image"];

    /// <inheritdoc />
    public PromptImageFeatures GetFeatures(string model)
        => model.Equals("gpt-image-2", StringComparison.OrdinalIgnoreCase) || model.StartsWith("gpt-image-2-", StringComparison.OrdinalIgnoreCase) ? PromptImageFeatures.None : PromptImageFeatures.Transparency;

    /// <inheritdoc />
    public string Choose(IReadOnlyList<PromptImageModel>? offered, PromptImageCapability capability)
    {
        (string hint, string fallback) = capability == PromptImageCapability.Strong ? ("sunburst", "gpt-image-2.6-sunburst") : ("flare", "gpt-image-2.6-flare");

        return offered?
            .Where(model => model.Features.HasFlag(PromptImageFeatures.Transparency) && model.Id.Contains(hint, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(model => model.Created ?? DateTimeOffset.MinValue)
            .ThenBy(model => model.Id.Length)
            .Select(model => model.Id)
            .FirstOrDefault() ?? fallback;
    }

    /// <inheritdoc />
    public PromptException Refusal(string text, HttpResponseMessage response)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(text);

            if (document.RootElement.TryGetProperty("error", out JsonElement error) && error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out JsonElement message) && message.ValueKind == JsonValueKind.String && message.GetString() is { Length: > 0 } reason)
            {
                string? code = error.TryGetProperty("code", out JsonElement given) && given.ValueKind == JsonValueKind.String ? given.GetString() : null;
                return response.Refusal(reason.Replace(apiKey, "<key>", StringComparison.Ordinal), code);
            }
        }
        catch (JsonException)
        {
        }

        return response.Refusal($"The image service answered {(int)response.StatusCode} {response.ReasonPhrase}.");
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PromptImageModel>> List(CancellationToken cancellation = default)
    {
        using HttpRequestMessage message = new(HttpMethod.Get, endpoint) { Headers = { Authorization = new AuthenticationHeaderValue("Bearer", apiKey) } };

        try
        {
            using HttpResponseMessage response = await http.SendAsync(message, cancellation);
            string text = await response.Content.ReadAsStringAsync(cancellation);

            if (!response.IsSuccessStatusCode)
            {
                throw Refusal(text, response);
            }

            return Read(text);
        }
        catch (Exception exception) when ((exception is HttpRequestException or TaskCanceledException or JsonException) && !cancellation.IsCancellationRequested)
        {
            throw exception.Unanswered($"The image service could not be asked for its models: {exception.Message}");
        }
    }

    private List<PromptImageModel> Read(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);

        if (!document.RootElement.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Array)
        {
            throw new PromptException("The image service answered without a list of models.");
        }

        List<PromptImageModel> models = [];

        foreach (JsonElement item in data.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("id", out JsonElement id) || id.ValueKind != JsonValueKind.String || id.GetString() is not { Length: > 0 } name || !prefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            DateTimeOffset? created = item.TryGetProperty("created", out JsonElement seconds) && seconds.ValueKind == JsonValueKind.Number && seconds.TryGetInt64(out long value) ? DateTimeOffset.FromUnixTimeSeconds(value) : null;
            models.Add(new PromptImageModel { Id = name, Features = GetFeatures(name), Created = created });
        }

        models.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        return models;
    }
}
