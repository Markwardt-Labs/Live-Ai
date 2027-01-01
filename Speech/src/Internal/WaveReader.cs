namespace Markwardt.LiveAi.Speech;

/// <summary>
/// Reads WAV recordings as the samples Whisper takes: 16 kHz, one channel.
/// </summary>
internal interface IWaveReader
{
    /// <summary>Reads a recording.</summary>
    /// <param name="recording">The content of a WAV recording.</param>
    /// <returns>The samples.</returns>
    /// <exception cref="InvalidDataException">The content is not a WAV recording that can be read.</exception>
    float[] Read(ReadOnlySpan<byte> recording);
}

/// <inheritdoc />
internal sealed class WaveReader : IWaveReader
{
    private readonly int rate = 16000;

    /// <inheritdoc />
    public float[] Read(ReadOnlySpan<byte> recording)
    {
        InvalidDataException unreadable = new("The recording is not a WAV file that can be read.");

        if (recording.Length < 12 || !recording[..4].SequenceEqual("RIFF"u8) || !recording.Slice(8, 4).SequenceEqual("WAVE"u8))
        {
            throw unreadable;
        }

        int format = 0;
        int channels = 0;
        int sampled = 0;
        int bits = 0;

        for (int at = 12; at + 8 <= recording.Length;)
        {
            ReadOnlySpan<byte> name = recording.Slice(at, 4);
            int size = (int)Math.Min(BitConverter.ToUInt32(recording.Slice(at + 4, 4)), (uint)(recording.Length - at - 8));
            ReadOnlySpan<byte> content = recording.Slice(at + 8, size);

            if (name.SequenceEqual("fmt "u8) && size >= 16)
            {
                format = BitConverter.ToUInt16(content);
                channels = BitConverter.ToUInt16(content[2..]);
                sampled = BitConverter.ToInt32(content[4..]);
                bits = BitConverter.ToUInt16(content[14..]);

                // The extensible format names the real one in its first two bytes of the sub format.
                if (format == 0xFFFE && size >= 26)
                {
                    format = BitConverter.ToUInt16(content[24..]);
                }
            }
            else if (name.SequenceEqual("data"u8))
            {
                if (channels < 1 || sampled < 1 || !((format == 1 && bits == 16) || (format == 3 && bits == 32)))
                {
                    throw unreadable;
                }

                int frame = channels * bits / 8;
                float[] mono = new float[content.Length / frame];

                for (int index = 0; index < mono.Length; index++)
                {
                    float sum = 0;

                    for (int channel = 0; channel < channels; channel++)
                    {
                        ReadOnlySpan<byte> sample = content[((index * frame) + (channel * bits / 8))..];
                        sum += bits == 16 ? BitConverter.ToInt16(sample) / 32768f : BitConverter.ToSingle(sample);
                    }

                    mono[index] = sum / channels;
                }

                return Resample(mono, sampled);
            }

            at += 8 + size + (size % 2);
        }

        throw unreadable;
    }

    private float[] Resample(float[] samples, int from)
    {
        if (from == rate || samples.Length == 0)
        {
            return samples;
        }

        float[] result = new float[(int)((long)samples.Length * rate / from)];

        for (int index = 0; index < result.Length; index++)
        {
            double position = (double)index * from / rate;
            int before = (int)position;
            float next = before + 1 < samples.Length ? samples[before + 1] : samples[before];
            result[index] = samples[before] + ((next - samples[before]) * (float)(position - before));
        }

        return result;
    }
}
