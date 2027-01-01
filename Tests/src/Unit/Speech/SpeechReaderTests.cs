namespace Markwardt.LiveAi.Tests;

public sealed class SpeechReaderTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("liveai-speech-").FullName;

    private readonly Mock<IWhisperEngine> engine = new();

    private string ModelFile => Path.Combine(folder, "models", "ggml-base.bin");

    public void Dispose()
        => Directory.Delete(folder, true);

    [Fact]
    public async Task Transcribe_JoinsWhatWasSaid_AndLeavesOutWhatIsNotSpeech()
    {
        Say([" Hello there. ", "[BLANK_AUDIO]", "(music)", "", " How are you?"]);
        string path = Path.Combine(folder, "recording.wav");
        await File.WriteAllBytesAsync(path, TestSound.Wave([1, 2, 3], 1, 16000));

        Assert.Equal("Hello there. How are you?", await Create().Transcribe(path));
        engine.Verify(mock => mock.Transcribe(ModelFile, It.IsAny<float[]>(), "auto", It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task Transcribe_DownloadsTheModelOnce()
    {
        Say(["Yes."]);
        SpeechReader reader = Create();
        byte[] recording = TestSound.Wave([1], 1, 16000);

        await reader.Transcribe(recording, "en");
        await reader.Transcribe(recording, "en");

        engine.Verify(mock => mock.OpenModel(SpeechModel.Base, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal("model", await File.ReadAllTextAsync(ModelFile));
    }

    [Fact]
    public async Task Prepare_ADownloadThatFails_LeavesNothingBehind()
    {
        Mock<Stream> broken = new();
        broken.Setup(mock => mock.CopyToAsync(It.IsAny<Stream>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("gone"));
        engine.Setup(mock => mock.OpenModel(It.IsAny<SpeechModel>(), It.IsAny<CancellationToken>())).ReturnsAsync(broken.Object);

        await Assert.ThrowsAsync<HttpRequestException>(() => Create().Prepare());

        Assert.Empty(Directory.GetFiles(Path.Combine(folder, "models")));
    }

    [Fact]
    public async Task Transcribe_NoFile_IsNotFound()
        => await Assert.ThrowsAsync<FileNotFoundException>(() => Create().Transcribe(Path.Combine(folder, "none.wav")));

    [Fact]
    public void Constructor_ChecksWhatItIsGiven()
    {
        Assert.Throws<ArgumentException>(() => new SpeechReader(" "));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpeechReader(folder, (SpeechModel)99));
    }

    private SpeechReader Create()
        => new(Path.Combine(folder, "models"), SpeechModel.Base, new WaveReader(), engine.Object);

    private void Say(IReadOnlyList<string> segments)
    {
        engine.Setup(mock => mock.OpenModel(SpeechModel.Base, It.IsAny<CancellationToken>())).ReturnsAsync(() => new MemoryStream("model"u8.ToArray()));
        engine.Setup(mock => mock.Transcribe(It.IsAny<string>(), It.IsAny<float[]>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(segments.ToAsyncEnumerable());
    }
}
