namespace Markwardt.LiveAi.Tests;

/// <summary>Makes recordings.</summary>
internal static class TestSound
{
    /// <summary>Makes a WAV file of 16 bit samples.</summary>
    /// <param name="samples">The samples, the channels in turn.</param>
    /// <param name="channels">The number of channels.</param>
    /// <param name="rate">The samples per second and channel.</param>
    /// <returns>The content of the file.</returns>
    public static byte[] Wave(short[] samples, short channels, int rate)
    {
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + (samples.Length * 2));
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channels);
        writer.Write(rate);
        writer.Write(rate * channels * 2);
        writer.Write((short)(channels * 2));
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(samples.Length * 2);

        foreach (short sample in samples)
        {
            writer.Write(sample);
        }

        return stream.ToArray();
    }
}
