namespace Markwardt.LiveAi;

/// <summary>
/// Makes images with a server that has the AUTOMATIC1111 API.
/// </summary>
/// <param name="baseUrl">The address of the server.</param>
/// <param name="models">The checkpoint to load for each capability a request asks for.</param>
/// <param name="width">The width when none is asked for.</param>
/// <param name="height">The height when none is asked for.</param>
/// <param name="steps">The sampling steps of a draft, a standard image and a high quality image, in that order.</param>
/// <param name="guidance">The guidance scale.</param>
/// <param name="promptGuide">Advice on how to describe an image, or <see langword="null" /> for the usual advice.</param>
/// <param name="http">Sends the requests, and is not disposed by the generator.</param>
internal sealed class StableDiffusionImageGenerator(Uri baseUrl, PromptImageModels models, int width, int height, int[] steps, double guidance, string? promptGuide, HttpClient http) : IPromptImageGenerator
{
    private readonly IStableDiffusionImageCatalog catalog = new StableDiffusionImageCatalog(baseUrl, http);

    private readonly string address = baseUrl.ToString().TrimEnd('/') + "/sdapi/v1/";

    /// <inheritdoc />
    public PromptImageFeatures Features => catalog.GetFeatures() | PromptImageFeatures.Editing | PromptImageFeatures.Mask | PromptImageFeatures.Strength
        | (models.Fast != models.Strong ? PromptImageFeatures.Capability : PromptImageFeatures.None);

    /// <inheritdoc />
    public string? PromptGuide { get; } = promptGuide ?? "Describe the image as comma separated phrases (the subject, the setting, the style, the lighting, the camera) rather than long sentences, and name what to avoid in negative_prompt. When you give images to edit, only one can be given, and the description is not an instruction: describe the whole image as it should be, and it is repainted from that. In a mask, white areas are repainted and black areas are kept.";

    /// <inheritdoc />
    public async Task<IReadOnlyList<PromptImageResult>> Generate(PromptImageRequest request, CancellationToken cancellation = default)
    {
        if (request.Images.Count > 1)
        {
            throw new PromptException(PromptFailureKind.Unsupported, "Stable Diffusion edits one image at a time.");
        }

        bool isEdit = request.Images.Count > 0;
        (int Width, int Height) size = isEdit && request.Images[0].ReadImageSize() is { } original ? Fit(original.Width, original.Height) : (width, height);
        JsonObject body = new()
        {
            ["prompt"] = request.Prompt,
            ["steps"] = steps[(int)request.Quality],
            ["width"] = Round(request.Width ?? size.Width),
            ["height"] = Round(request.Height ?? size.Height),
            ["cfg_scale"] = guidance,
            ["seed"] = request.Seed ?? -1,
            ["batch_size"] = Math.Clamp(request.Count, 1, 4),
            ["n_iter"] = 1,
            ["send_images"] = true,
            ["save_images"] = false
        };

        if (!string.IsNullOrWhiteSpace(request.NegativePrompt))
        {
            body["negative_prompt"] = request.NegativePrompt;
        }

        if (isEdit)
        {
            body["init_images"] = new JsonArray(Convert.ToBase64String(request.Images[0].Span));
            body["denoising_strength"] = Math.Clamp(request.Strength ?? 0.75, 0, 1);

            if (request.Mask is { } mask)
            {
                body["mask"] = Convert.ToBase64String(mask.Span);
            }
        }

        body["override_settings"] = new JsonObject { ["sd_model_checkpoint"] = models.For(request.Capability ?? PromptImageCapability.Fast) };
        body["override_settings_restore_afterwards"] = false;

        try
        {
            using StringContent content = new(body.ToJsonString(), Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await http.PostAsync(address + (isEdit ? "img2img" : "txt2img"), content, cancellation);
            string text = await response.Content.ReadAsStringAsync(cancellation);

            if (isEdit && response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new PromptException(PromptFailureKind.Unsupported, $"The Stable Diffusion server at {baseUrl} has no image to image endpoint (/sdapi/v1/img2img), so it cannot edit images.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw catalog.Refusal(text, response);
            }

            return Read(text);
        }
        catch (HttpRequestException exception) when (!cancellation.IsCancellationRequested)
        {
            throw exception.Unanswered($"The Stable Diffusion server at {baseUrl} could not be reached ({exception.Message}). Start it with its API turned on.");
        }
        catch (Exception exception) when ((exception is TaskCanceledException or JsonException or FormatException) && !cancellation.IsCancellationRequested)
        {
            throw exception.Unanswered($"The Stable Diffusion server could not be used: {exception.Message}");
        }
    }

    // Scaled down as a whole, so that an original larger than what is made keeps its shape.
    private (int Width, int Height) Fit(int originalWidth, int originalHeight)
    {
        double scale = Math.Min(1, 2048.0 / Math.Max(originalWidth, originalHeight));
        return ((int)Math.Round(originalWidth * scale), (int)Math.Round(originalHeight * scale));
    }

    private int Round(int pixels)
        => Math.Clamp((int)Math.Round(pixels / 8.0) * 8, 64, 2048);

    private IReadOnlyList<PromptImageResult> Read(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);

        if (!document.RootElement.TryGetProperty("images", out JsonElement images) || images.ValueKind != JsonValueKind.Array || images.GetArrayLength() == 0)
        {
            throw new PromptException("The Stable Diffusion server answered without any image.");
        }

        long[] seeds = [];

        if (document.RootElement.TryGetProperty("info", out JsonElement info) && info.ValueKind == JsonValueKind.String)
        {
            try
            {
                using JsonDocument details = JsonDocument.Parse(info.GetString()!);
                seeds = details.RootElement.TryGetProperty("all_seeds", out JsonElement all) && all.ValueKind == JsonValueKind.Array ? [.. all.EnumerateArray().Where(seed => seed.ValueKind == JsonValueKind.Number).Select(seed => seed.GetInt64())] : [];
            }
            catch (JsonException)
            {
            }
        }

        return [.. images.EnumerateArray().Where(image => image.ValueKind == JsonValueKind.String).Select((image, index) => new PromptImageResult { Content = Convert.FromBase64String(image.GetString()!), Seed = index < seeds.Length ? seeds[index] : null })];
    }
}
