namespace Markwardt.LiveAi.Speech;

/// <summary>
/// Runs Whisper, and gets its models.
/// </summary>
internal interface IWhisperEngine
{
    /// <summary>Starts downloading a model.</summary>
    /// <param name="model">The model.</param>
    /// <param name="cancellation">Cancels the download.</param>
    /// <returns>The content of the model.</returns>
    Task<Stream> OpenModel(SpeechModel model, CancellationToken cancellation = default);

    /// <summary>Turns sound into text.</summary>
    /// <param name="modelFile">The file of the model.</param>
    /// <param name="samples">The sound, 16 kHz and one channel.</param>
    /// <param name="language">The code of the language, or <c>auto</c>.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The segments of the text, in order.</returns>
    IAsyncEnumerable<string> Transcribe(string modelFile, float[] samples, string language, CancellationToken cancellation = default);
}

/// <inheritdoc />
internal sealed class WhisperEngine : IWhisperEngine
{
    /// <inheritdoc />
    public Task<Stream> OpenModel(SpeechModel model, CancellationToken cancellation = default)
        => WhisperGgmlDownloader.Default.GetGgmlModelAsync(
            model switch
            {
                SpeechModel.Tiny => GgmlType.Tiny,
                SpeechModel.Small => GgmlType.Small,
                SpeechModel.Medium => GgmlType.Medium,
                SpeechModel.Large => GgmlType.LargeV3,
                _ => GgmlType.Base
            },
            cancellationToken: cancellation);

    /// <inheritdoc />
    public async IAsyncEnumerable<string> Transcribe(string modelFile, float[] samples, string language, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        using WhisperFactory factory = WhisperFactory.FromPath(modelFile);
        await using WhisperProcessor processor = factory.CreateBuilder().WithLanguage(language).Build();

        await foreach (SegmentData segment in processor.ProcessAsync(samples, cancellation))
        {
            yield return segment.Text;
        }
    }
}
