namespace Markwardt.LiveAi;

/// <summary>
/// Saves the images a session is given in its session storage, so that the AI can edit them.
/// </summary>
internal interface IPromptImageAttachments
{
    /// <summary>
    /// Saves each PNG, JPEG and WebP image among some attachments.
    /// </summary>
    /// <param name="storage">The session storage.</param>
    /// <param name="storageName">The name the AI knows the session storage by.</param>
    /// <param name="attachments">The attachments.</param>
    /// <param name="cancellation">Cancels the saving.</param>
    /// <returns>The notes that tell the AI where each image is, or that it cannot be edited.</returns>
    Task<IReadOnlyList<string>> Save(IStore storage, string storageName, IReadOnlyList<PromptAttachment> attachments, CancellationToken cancellation = default);
}

/// <inheritdoc />
internal sealed class PromptImageAttachments : IPromptImageAttachments
{
    private readonly SemaphoreSlim saving = new(1, 1);

    private readonly int imageLimit = 5 * 1024 * 1024;

    private readonly string folder = "attachments";

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> Save(IStore storage, string storageName, IReadOnlyList<PromptAttachment> attachments, CancellationToken cancellation = default)
    {
        List<string> notes = [];
        await saving.WaitAsync(cancellation);

        try
        {
            foreach (PromptAttachment attachment in attachments)
            {
                string type = attachment.Content.ToImageMediaType();

                if (type is not ("image/png" or "image/jpeg" or "image/webp"))
                {
                    continue;
                }

                string name = attachment.Name.ReplaceLineEndings(" ").Replace('"', '\'');

                if (attachment.Content.Length > imageLimit)
                {
                    notes.Add($"The attached image \"{name}\" is larger than {imageLimit / 1024 / 1024} MB, so it cannot be edited with generate_image.");
                    continue;
                }

                try
                {
                    string path = await Write(storage, attachment, type, cancellation);
                    notes.Add($"The attached image \"{name}\" is also saved at {storageName}/{path}, so you can edit it with generate_image.");
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    notes.Add($"The attached image \"{name}\" could not be saved, so it cannot be edited with generate_image: {exception.Message}");
                }
            }
        }
        finally
        {
            saving.Release();
        }

        return notes;
    }

    private async Task<string> Write(IStore storage, PromptAttachment attachment, string type, CancellationToken cancellation)
    {
        string stem = Stem(attachment.Name);
        await storage.CreateFolder(folder, cancellation);

        for (int number = 1; ; number++)
        {
            string path = $"{folder}/{stem}{(number > 1 ? $"-{number}" : string.Empty)}{type.ToExtension()}";

            if (await storage.Exists(path, cancellation))
            {
                // The same image again, as when input that was not taken is given with the next prompt.
                if (await Holds(storage, path, attachment.Content, cancellation))
                {
                    return path;
                }

                continue;
            }

            try
            {
                await using Stream stream = await storage.Open(path, StoreOpenMode.Create, cancellation);
                await stream.WriteAsync(attachment.Content, cancellation);
            }
            catch (IOException) when (!cancellation.IsCancellationRequested)
            {
                if (await storage.Exists(path, cancellation))
                {
                    await storage.Delete(path, cancellation);
                }

                throw;
            }

            return path;
        }
    }

    private async Task<bool> Holds(IStore storage, string path, ReadOnlyMemory<byte> content, CancellationToken cancellation)
    {
        if (await storage.IsFolder(path, cancellation) || await storage.GetSize(path, cancellation) != content.Length)
        {
            return false;
        }

        await using Stream stream = await storage.Open(path, StoreOpenMode.Read, cancellation);
        byte[] found = new byte[content.Length];
        int read = await stream.ReadAtLeastAsync(found, found.Length, false, cancellation);
        return read == found.Length && content.Span.SequenceEqual(found);
    }

    private string Stem(string name)
    {
        string stem = Path.GetFileNameWithoutExtension(name.Replace('\\', '/').Split('/')[^1]);
        string safe = new([.. stem.Select(character => char.IsLetterOrDigit(character) || character is '-' or '_' or '.' or ' ' ? character : '_')]);
        safe = safe.Trim(' ', '.');
        return safe.Length == 0 ? "image" : safe[..Math.Min(safe.Length, 80)].TrimEnd(' ', '.');
    }
}
