namespace Markwardt.LiveAi.Tests;

public sealed class WaveReaderTests
{
    [Fact]
    public void Read_MakesOneChannelAtSixteenKilohertz()
    {
        short[] samples = [.. Enumerable.Range(0, 3200).Select(index => (short)(index % 2 == 0 ? 16384 : 0))];

        float[] result = new WaveReader().Read(TestSound.Wave(samples, 2, 32000));

        Assert.Equal(800, result.Length);
        Assert.Equal(0.25f, result[10], 3);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a recording")]
    [InlineData("RIFF0000WAVE")]
    public void Read_SomethingElse_IsRefused(string content)
        => Assert.Throws<InvalidDataException>(() => new WaveReader().Read(Encoding.UTF8.GetBytes(content)));

    [Fact]
    public void Read_CutShort_NeverReadsPastTheEnd()
    {
        byte[] whole = TestSound.Wave([1, 2, 3, 4], 1, 16000);

        for (int length = 0; length < whole.Length; length++)
        {
            try
            {
                new WaveReader().Read(whole.AsSpan(0, length));
            }
            catch (InvalidDataException)
            {
            }
        }
    }
}
