namespace Markwardt.LiveAi;

/// <summary>
/// Makes images with the OpenAI image API on the model of the capability each request asks for: the one named for it, or else the newest of its kind (Flare for <see cref="PromptImageCapability.Fast" />, Sunburst for <see cref="PromptImageCapability.Strong" />) among the models the key can use.
/// </summary>
/// <param name="apiKey">The API key.</param>
/// <param name="models">The models named, or <see langword="null" /> for none.</param>
/// <param name="baseUrl">The address of the API with its version path.</param>
/// <param name="handler">Sends the requests, or <see langword="null" /> for the usual one.</param>
internal sealed class OpenAiCapabilityImageGenerator(string apiKey, PromptImageModels? models, Uri baseUrl, HttpMessageHandler? handler = null) : IPromptImageGenerator
{
    private readonly SemaphoreSlim resolving = new(1, 1);

    private readonly Dictionary<PromptImageCapability, IPromptImageGenerator> made = [];

    private IReadOnlyList<PromptImageModel>? listed;

    /// <inheritdoc />
    public PromptImageFeatures Features
    {
        get
        {
            using HttpClient unused = new();
            OpenAiImageCatalog catalog = new(apiKey, baseUrl, unused);
            bool isTransparent = new[] { models?.Fast, models?.Strong }.All(model => model is null || catalog.GetFeatures(model).HasFlag(PromptImageFeatures.Transparency));
            bool isOneModel = models is { Fast: { } fast, Strong: { } strong } && fast == strong;
            return PromptImageFeatures.Editing | PromptImageFeatures.Mask | PromptImageFeatures.References
                | (isTransparent ? PromptImageFeatures.Transparency : PromptImageFeatures.None)
                | (isOneModel ? PromptImageFeatures.None : PromptImageFeatures.Capability);
        }
    }

    /// <inheritdoc />
    public string? PromptGuide => "When you give images to edit, the description says what to change; a mask is a PNG of the same size as the first image whose fully transparent areas mark what to change, and it guides the edit rather than confining it.";

    /// <inheritdoc />
    public async Task<IReadOnlyList<PromptImageResult>> Generate(PromptImageRequest request, CancellationToken cancellation = default)
        => await (await Resolve(request.Capability ?? PromptImageCapability.Fast, cancellation)).Generate(request, cancellation);

    private async Task<IPromptImageGenerator> Resolve(PromptImageCapability capability, CancellationToken cancellation)
    {
        await resolving.WaitAsync(cancellation);

        try
        {
            if (made.TryGetValue(capability, out IPromptImageGenerator? known))
            {
                return known;
            }

            (string model, bool isSettled) = models?.For(capability) is { } named ? (named, true) : await Choose(capability, cancellation);
            IPromptImageGenerator generator = new OpenAiImageGenerator(apiKey, model, baseUrl, new HttpClient(handler ?? new SocketsHttpHandler(), handler is null) { Timeout = TimeSpan.FromMinutes(5) });

            // A fallback chosen because the models could not be listed serves this request only.
            if (isSettled)
            {
                made[capability] = generator;
            }

            return generator;
        }
        finally
        {
            resolving.Release();
        }
    }

    private async Task<(string Model, bool IsSettled)> Choose(PromptImageCapability capability, CancellationToken cancellation)
    {
        (string hint, string fallback) = capability == PromptImageCapability.Strong ? ("sunburst", "gpt-image-2.6-sunburst") : ("flare", "gpt-image-2.6-flare");
        IReadOnlyList<PromptImageModel>? offered = await Models(cancellation);

        string? newest = offered?
            .Where(model => model.Features.HasFlag(PromptImageFeatures.Transparency) && model.Id.Contains(hint, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(model => model.Created ?? DateTimeOffset.MinValue)
            .ThenBy(model => model.Id.Length)
            .Select(model => model.Id)
            .FirstOrDefault();

        return (newest ?? fallback, offered is not null);
    }

    private async Task<IReadOnlyList<PromptImageModel>?> Models(CancellationToken cancellation)
    {
        if (listed is not null)
        {
            return listed;
        }

        try
        {
            using HttpClient http = handler is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(30) } : new HttpClient(handler, false) { Timeout = TimeSpan.FromSeconds(30) };
            return listed = await new OpenAiImageCatalog(apiKey, baseUrl, http).List(cancellation);
        }
        catch (PromptException)
        {
            return null;
        }
    }
}
