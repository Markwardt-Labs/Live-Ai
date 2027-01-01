namespace Markwardt.LiveAi.Speech;

/// <summary>
/// Turns recorded speech into text on this machine.
/// </summary>
public interface ISpeechReader
{
    /// <summary>
    /// Downloads the model if it is not there yet, so that the first recording does not wait for it.
    /// </summary>
    /// <param name="cancellation">Cancels the download.</param>
    /// <returns>A task that ends when the model is there.</returns>
    /// <exception cref="HttpRequestException">The model could not be downloaded.</exception>
    Task Prepare(CancellationToken cancellation = default);

    /// <summary>
    /// Turns a recording into text, downloading the model first if it is not there yet.
    /// </summary>
    /// <param name="path">A WAV file.</param>
    /// <param name="language">The code of the language spoken, such as <c>en</c>, or null to recognise it.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The text, which is empty when nothing was said.</returns>
    /// <exception cref="FileNotFoundException">There is no such file.</exception>
    /// <exception cref="InvalidDataException">The file is not a WAV recording that can be read, or is too large.</exception>
    /// <exception cref="HttpRequestException">The model could not be downloaded.</exception>
    Task<string> Transcribe(string path, string? language = null, CancellationToken cancellation = default);

    /// <summary>
    /// Turns a recording into text, downloading the model first if it is not there yet.
    /// </summary>
    /// <param name="recording">The content of a WAV file.</param>
    /// <param name="language">The code of the language spoken, such as <c>en</c>, or null to recognise it.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The text, which is empty when nothing was said.</returns>
    /// <exception cref="InvalidDataException">The content is not a WAV recording that can be read, or is too large.</exception>
    /// <exception cref="HttpRequestException">The model could not be downloaded.</exception>
    Task<string> Transcribe(ReadOnlyMemory<byte> recording, string? language = null, CancellationToken cancellation = default);
}

/// <inheritdoc />
public sealed class SpeechReader : ISpeechReader
{
    /// <summary>
    /// Creates a reader.
    /// </summary>
    /// <param name="modelFolder">The folder the model is kept in, which is created when it is needed.</param>
    /// <param name="model">The model to use.</param>
    /// <exception cref="ArgumentException"><paramref name="modelFolder"/> is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="model"/> is not a model.</exception>
    public SpeechReader(string modelFolder, SpeechModel model = SpeechModel.Base)
        : this(modelFolder, model, new WaveReader(), new WhisperEngine())
    {
    }

    /// <summary>
    /// Creates a reader on the given parts.
    /// </summary>
    /// <param name="modelFolder">The folder the model is kept in.</param>
    /// <param name="model">The model to use.</param>
    /// <param name="wave">Reads the recordings.</param>
    /// <param name="engine">Downloads and runs the model.</param>
    internal SpeechReader(string modelFolder, SpeechModel model, IWaveReader wave, IWhisperEngine engine)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelFolder);

        if (!Enum.IsDefined(model))
        {
            throw new ArgumentOutOfRangeException(nameof(model), model, "There is no such speech model.");
        }

        this.model = model;
        this.wave = wave;
        this.engine = engine;
        modelFile = Path.Combine(Path.GetFullPath(modelFolder), $"ggml-{model.ToString().ToLowerInvariant()}.bin");
    }

    private readonly SemaphoreSlim gate = new(1, 1);

    private readonly Regex annotation = new(@"^[\[(].*[\])]$");

    private readonly long sizeLimit = 100 * 1024 * 1024;

    private readonly SpeechModel model;

    private readonly IWaveReader wave;

    private readonly IWhisperEngine engine;

    private readonly string modelFile;

    /// <inheritdoc />
    public async Task Prepare(CancellationToken cancellation = default)
    {
        await gate.WaitAsync(cancellation);

        try
        {
            await Download(cancellation);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<string> Transcribe(string path, string? language = null, CancellationToken cancellation = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        FileInfo file = new(path);

        if (!file.Exists)
        {
            throw new FileNotFoundException($"There is no recording at '{path}'.", path);
        }

        CheckSize(file.Length);
        return await Transcribe(await File.ReadAllBytesAsync(path, cancellation), language, cancellation);
    }

    /// <inheritdoc />
    public async Task<string> Transcribe(ReadOnlyMemory<byte> recording, string? language = null, CancellationToken cancellation = default)
    {
        CheckSize(recording.Length);
        float[] samples = wave.Read(recording.Span);
        await gate.WaitAsync(cancellation);

        try
        {
            await Download(cancellation);
            StringBuilder text = new();

            await foreach (string segment in engine.Transcribe(modelFile, samples, language ?? "auto", cancellation))
            {
                string part = segment.Trim();

                // Whisper writes what is not speech in brackets, such as [BLANK_AUDIO] or (music).
                if (part.Length > 0 && !annotation.IsMatch(part))
                {
                    text.Append(text.Length > 0 ? " " : "").Append(part);
                }
            }

            return text.ToString();
        }
        finally
        {
            gate.Release();
        }
    }

    private void CheckSize(long size)
    {
        if (size > sizeLimit)
        {
            throw new InvalidDataException("The recording is larger than 100 MiB.");
        }
    }

    private async Task Download(CancellationToken cancellation)
    {
        if (File.Exists(modelFile))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(modelFile)!);

        // Another process may be downloading the same model, so each writes a file of its own and the finished one is moved in.
        string partial = $"{modelFile}.{Guid.NewGuid():N}.partial";

        try
        {
            await using (Stream source = await engine.OpenModel(model, cancellation))
            {
                await using FileStream target = File.Create(partial);
                await source.CopyToAsync(target, cancellation);
            }

            File.Move(partial, modelFile, true);
        }
        finally
        {
            File.Delete(partial);
        }
    }
}
