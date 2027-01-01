namespace Markwardt.LiveAi;

/// <summary>
/// Builds the tools that show the AI an image and make one.
/// </summary>
internal interface IImageTools
{
    /// <summary>
    /// Builds the tool that shows the AI an image of a store.
    /// </summary>
    /// <param name="store">The files the image is read from, with the session storage and the temporary folder at their names in its top level.</param>
    /// <returns>The tool.</returns>
    PromptTool CreateView(IStore store);

    /// <summary>
    /// Builds the tool that makes an image with a generator and saves it in a store.
    /// </summary>
    /// <param name="store">Where the images are saved, with the session storage and the temporary folder at their names in its top level.</param>
    /// <param name="generator">Makes the images, and decides what the tool offers.</param>
    /// <param name="isEditing">Whether the session allows images to be edited, which the generator has to be able to do as well.</param>
    /// <returns>The tool.</returns>
    PromptTool CreateGenerate(IStore store, IPromptImageGenerator generator, bool isEditing = false);
}

/// <inheritdoc />
/// <param name="locks">Keeps two changes of one file apart, or <see langword="null" /> for the locks all sessions share.</param>
/// <param name="reader">Reads images up to a limit, or <see langword="null" /> for the default.</param>
internal sealed class ImageTools(IPathLocks? locks = null, IBoundedReader? reader = null) : IImageTools
{
    private readonly IPathLocks changing = locks ?? PathLocks.Shared;

    private readonly IBoundedReader reader = reader ?? new BoundedReader();

    private readonly int imageLimit = 5 * 1024 * 1024;

    private readonly int generateMaxCount = 4;

    private readonly int referenceMaxCount = 16;

    private readonly string[] imageExtensions = [".png", ".jpg", ".webp", ".gif"];

    /// <inheritdoc />
    public PromptTool CreateView(IStore store)
        => PromptTool.Create(LibraryToolNames.Image, $"Shows you an image file (PNG, JPEG, GIF or WebP, up to 5 MB) that you can read with the file tools, such as a screenshot or a picture in the project, with the same paths as the file tools (relative to the workspace, or starting with {PromptStorageNames.Session} or {PromptStorageNames.Temp}). The file tools only read text, so they cannot show you an image.", ToolJson.Default.ImageInput, null, (input, cancellation) => ViewImage(store, input, cancellation));

    /// <inheritdoc />
    public PromptTool CreateGenerate(IStore store, IPromptImageGenerator generator, bool isEditing = false)
    {
        PromptImageFeatures features = generator.Features;
        JsonObject properties = new()
        {
            ["prompt"] = new JsonObject { ["type"] = "string", ["description"] = "What the image is to show." },
            ["path"] = new JsonObject { ["type"] = "string", ["description"] = $"Where to save the image, as with the file tools{(store.IsReadOnly ? $", in {PromptStorageNames.Session} or {PromptStorageNames.Temp}, as the workspace can only be read" : string.Empty)}. The file type is added or corrected from what is made, a number is added when count is more than 1, and an existing file is never replaced." },
            ["width"] = new JsonObject { ["type"] = "integer", ["description"] = "The width in pixels; it is rounded to what the generator can make. Leave it out for the generator's own size." },
            ["height"] = new JsonObject { ["type"] = "integer", ["description"] = "The height in pixels, like width." },
            ["quality"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("draft", "standard", "high"), ["description"] = "draft is fast and cheap, for a first look; high takes longest and costs most. Default standard." },
            ["count"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = generateMaxCount, ["description"] = "How many images to make; each is a different version." }
        };

        bool canEdit = isEditing && features.HasFlag(PromptImageFeatures.Editing);

        if (canEdit)
        {
            bool takesReferences = features.HasFlag(PromptImageFeatures.References);
            properties["images"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["minItems"] = 1, ["maxItems"] = takesReferences ? referenceMaxCount : 1, ["description"] = $"Existing PNG, JPEG or WebP files to edit (up to 5 MB each), with the same paths as the file tools{(takesReferences ? ": the one to edit first, then any to take things from" : ": one image")}. Leave it out to make a new image." };

            if (features.HasFlag(PromptImageFeatures.Mask))
            {
                properties["mask"] = new JsonObject { ["type"] = "string", ["description"] = "An image file of the same size as the first of images that marks what of it to change." };
            }

            if (features.HasFlag(PromptImageFeatures.Strength))
            {
                properties["strength"] = new JsonObject { ["type"] = "number", ["minimum"] = 0, ["maximum"] = 1, ["description"] = "How far an edit may move from the original: near 0 keeps it almost as it is, 1 all but ignores it. Default 0.75." };
            }
        }

        if (features.HasFlag(PromptImageFeatures.Capability))
        {
            properties["capability"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("fast", "strong"), ["description"] = $"Which image model to use: fast is the everyday one, for most images, final ones included; strong is for fine detail such as dense text{(canEdit ? " and for precise edits" : string.Empty)}. Default fast." };
        }

        if (features.HasFlag(PromptImageFeatures.Transparency))
        {
            properties["transparent"] = new JsonObject { ["type"] = "boolean", ["description"] = "Make the background transparent, for an icon or a sprite." };
        }

        if (features.HasFlag(PromptImageFeatures.NegativePrompt))
        {
            properties["negative_prompt"] = new JsonObject { ["type"] = "string", ["description"] = "What to keep out of the image." };
        }

        if (features.HasFlag(PromptImageFeatures.Seed))
        {
            properties["seed"] = new JsonObject { ["type"] = "integer", ["description"] = "A number that makes the image repeatable: the same prompt and seed give the same image. The seed used is reported." };
        }

        JsonObject schema = new() { ["type"] = "object", ["properties"] = properties, ["required"] = new JsonArray("prompt", "path") };
        string description = $"Makes an image from a description{(canEdit ? ", or edits existing images," : string.Empty)} and saves it as a {(canEdit ? "new " : string.Empty)}file (PNG, JPEG, GIF or WebP, as the generator makes it). It can take from seconds to minutes and may cost money, so ask for what you need and no more; use quality draft to try an idea first. It does not show you the image: use view_image where it is offered to look at the result.{(generator.PromptGuide is { Length: > 0 } guide ? " " + guide : string.Empty)}";

        return new PromptTool { Name = LibraryToolNames.GenerateImage, Description = description, InputSchema = PromptJson.Element(schema), Handler = async (call, cancellation) => await GenerateImage(store, generator, canEdit, call.Arguments, cancellation) };
    }

    private async Task<PromptToolResult> ViewImage(IStore store, ImageInput input, CancellationToken cancellation = default)
    {
        string path = (input.Path ?? string.Empty).Cleaned();

        if (path.Length == 0)
        {
            throw new InvalidOperationException("Give the path of the image.");
        }

        string type = path.ToMediaType();

        if (!type.IsImage())
        {
            throw new InvalidOperationException("Only PNG, JPEG, GIF and WebP images can be shown.");
        }

        ReadOnlyMemory<byte> content = await reader.ReadBytes(store, path, imageLimit, "image", cancellation);

        // The name can say another type than the content is of, which a model refuses.
        string shown = content.ToImageMediaType();

        if (!shown.IsImage())
        {
            throw new InvalidOperationException($"The content of '{path}' is not a PNG, JPEG, GIF or WebP image, whatever its name says.");
        }

        return new PromptToolResult { Text = $"The image {path}:", Files = [new PromptAttachment { Name = Path.GetFileName(path), MediaType = shown, Content = content }] };
    }

    private async Task<string> GenerateImage(IStore store, IPromptImageGenerator generator, bool canEdit, JsonElement arguments, CancellationToken cancellation)
    {
        string prompt = Text(arguments, "prompt")?.Trim() ?? string.Empty;
        string path = (Text(arguments, "path") ?? string.Empty).Cleaned();

        if (prompt.Length == 0 || path.Length == 0)
        {
            throw new InvalidOperationException("Give a description (prompt) and a path to save the image at.");
        }

        PromptImageFeatures features = generator.Features;
        int count = Number(arguments, "count") is { } asked ? (int)Math.Clamp(asked, 1, generateMaxCount) : 1;
        (IReadOnlyList<ReadOnlyMemory<byte>> inputs, ReadOnlyMemory<byte>? mask) = await ReadInputs(store, features, canEdit, arguments, cancellation);
        PromptImageRequest request = new()
        {
            Images = inputs,
            Mask = mask,
            Strength = inputs.Count > 0 && features.HasFlag(PromptImageFeatures.Strength) && arguments.TryGetProperty("strength", out JsonElement strength) && strength.ValueKind == JsonValueKind.Number ? Math.Clamp(strength.GetDouble(), 0, 1) : null,
            Prompt = prompt,
            Width = Number(arguments, "width") is { } width ? (int)Math.Clamp(width, 64, 4096) : null,
            Height = Number(arguments, "height") is { } height ? (int)Math.Clamp(height, 64, 4096) : null,
            Count = count,
            Quality = Text(arguments, "quality")?.ToLowerInvariant() switch { "draft" => PromptImageQuality.Draft, "high" => PromptImageQuality.High, _ => PromptImageQuality.Standard },
            Transparent = features.HasFlag(PromptImageFeatures.Transparency) && arguments.TryGetProperty("transparent", out JsonElement transparent) && transparent.ValueKind == JsonValueKind.True,
            NegativePrompt = features.HasFlag(PromptImageFeatures.NegativePrompt) ? Text(arguments, "negative_prompt") : null,
            Seed = features.HasFlag(PromptImageFeatures.Seed) ? Number(arguments, "seed") : null,
            Capability = features.HasFlag(PromptImageFeatures.Capability) ? Text(arguments, "capability")?.ToLowerInvariant() switch { "fast" => PromptImageCapability.Fast, "strong" => PromptImageCapability.Strong, _ => null } : null
        };

        string stem = Path.GetExtension(path) is { Length: > 0 } known && known.ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" ? path[..^Path.GetExtension(path).Length] : path;

        foreach (string candidate in Candidates(stem, count))
        {
            if (await store.Exists(candidate, cancellation))
            {
                throw new InvalidOperationException($"'{candidate}' is already there; give a path that is not taken.");
            }
        }

        IReadOnlyList<PromptImageResult> images = await generator.Generate(request, cancellation);

        if (images.Count == 0)
        {
            throw new InvalidOperationException("The generator made no image.");
        }

        string[] types = [.. images.Select(image => image.Content.ToImageMediaType())];

        if (types.Any(type => !type.IsImage()))
        {
            throw new InvalidOperationException("The generator made something that is not a PNG, JPEG, GIF or WebP image.");
        }

        StringBuilder text = new();

        for (int index = 0; index < images.Count; index++)
        {
            PromptImageResult image = images[index];
            string target = (images.Count > 1 ? $"{stem}-{index + 1}" : stem) + types[index].ToExtension();

            using IDisposable held = await changing.Hold(store, [target], cancellation);

            try
            {
                if (Path.GetDirectoryName(target.Replace('\\', '/'))?.Replace('\\', '/') is { Length: > 0 } folder)
                {
                    await store.CreateFolder(folder, cancellation);
                }

                await using Stream stream = await store.Open(target, StoreOpenMode.Create, cancellation);
                await stream.WriteAsync(image.Content, cancellation);
            }
            catch (IOException exception)
            {
                throw new InvalidOperationException($"The image could not be saved as '{target}': {exception.Message}{(text.Length > 0 ? $"\n{text.ToString().TrimEnd()}" : string.Empty)}");
            }

            text.Append(CultureInfo.InvariantCulture, $"Saved {target} ({Size(image.Content.Length)}{(image.Seed is { } seed ? $", seed {seed}" : string.Empty)}).\n");
        }

        return text.ToString().TrimEnd();
    }

    private async Task<(IReadOnlyList<ReadOnlyMemory<byte>> Images, ReadOnlyMemory<byte>? Mask)> ReadInputs(IStore store, PromptImageFeatures features, bool canEdit, JsonElement arguments, CancellationToken cancellation)
    {
        JsonElement given = default;
        bool hasImages = arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty("images", out given) && given.ValueKind != JsonValueKind.Null;
        string[] paths = !hasImages ? [] : given.ValueKind == JsonValueKind.Array ? [.. given.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.String ? item.GetString()!.Cleaned() : string.Empty)] : [string.Empty];
        string mask = (Text(arguments, "mask") ?? string.Empty).Cleaned();

        if (paths.Any(path => path.Length == 0))
        {
            throw new InvalidOperationException("Give images as a list of paths.");
        }

        if (paths.Length > 0 && !canEdit)
        {
            throw new InvalidOperationException("Images cannot be edited here.");
        }

        if (paths.Length == 0 && (mask.Length > 0 || Number(arguments, "strength") is not null || (arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty("strength", out JsonElement strength) && strength.ValueKind == JsonValueKind.Number)))
        {
            throw new InvalidOperationException("A mask or a strength goes with images to edit; give images, or leave them out.");
        }

        int limit = features.HasFlag(PromptImageFeatures.References) ? referenceMaxCount : 1;

        if (paths.Length > limit)
        {
            throw new InvalidOperationException(limit == 1 ? "Only one image can be edited at a time." : $"Give at most {limit} images.");
        }

        if (mask.Length > 0 && !features.HasFlag(PromptImageFeatures.Mask))
        {
            throw new InvalidOperationException("A mask cannot be used here.");
        }

        List<ReadOnlyMemory<byte>> images = [];

        foreach (string path in paths)
        {
            images.Add(await ReadInput(store, path, cancellation));
        }

        return (images, mask.Length > 0 ? await ReadInput(store, mask, cancellation) : null);
    }

    private async Task<ReadOnlyMemory<byte>> ReadInput(IStore store, string path, CancellationToken cancellation)
    {
        ReadOnlyMemory<byte> content = await reader.ReadBytes(store, path, imageLimit, "image", cancellation);
        return content.ToImageMediaType() is "image/png" or "image/jpeg" or "image/webp" ? content : throw new InvalidOperationException($"'{path}' is not a PNG, JPEG or WebP image, whatever its name says.");
    }

    private IEnumerable<string> Candidates(string stem, int count)
        => imageExtensions.Select(extension => stem + extension).Concat(Enumerable.Range(1, count > 1 ? count : 0).SelectMany(number => imageExtensions.Select(extension => $"{stem}-{number}{extension}")));

    private string Size(int bytes)
        => bytes < 1024 ? $"{bytes} bytes" : bytes < 1024 * 1024 ? $"{(bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture)} KB" : $"{(bytes / 1024.0 / 1024.0).ToString("0.#", CultureInfo.InvariantCulture)} MB";

    private string? Text(JsonElement arguments, string name)
        => arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private long? Number(JsonElement arguments, string name)
        => arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number) ? number : null;

    /// <summary>
    /// The arguments of the tool that shows an image.
    /// </summary>
    /// <param name="Path">The path of the image file.</param>
    internal sealed record ImageInput(string? Path = null);
}
