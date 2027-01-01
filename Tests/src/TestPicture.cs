namespace Markwardt.LiveAi.Tests;

/// <summary>
/// Makes real pictures.
/// </summary>
internal static class TestPicture
{
    /// <summary>
    /// Makes a PNG of noise, which does not get smaller when it is packed.
    /// </summary>
    /// <param name="size">The width and height in pixels; 900 gives about 2.4 MB.</param>
    /// <returns>The file.</returns>
    public static byte[] Png(int size)
    {
        byte[] rows = new byte[size * ((size * 3) + 1)];
        new Random(1).NextBytes(rows);

        for (int row = 0; row < size; row++)
        {
            rows[row * ((size * 3) + 1)] = 0;
        }

        using MemoryStream packed = new();

        using (ZLibStream zip = new(packed, CompressionLevel.Fastest, true))
        {
            zip.Write(rows);
        }

        byte[] header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, size);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), size);
        (header[8], header[9]) = (8, 2);
        return [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. Chunk("IHDR", header), .. Chunk("IDAT", packed.ToArray()), .. Chunk("IEND", [])];
    }

    private static byte[] Chunk(string name, byte[] content)
    {
        byte[] named = [.. Encoding.ASCII.GetBytes(name), .. content];
        byte[] length = new byte[4];
        byte[] check = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, content.Length);
        BinaryPrimitives.WriteUInt32BigEndian(check, Check(named));
        return [.. length, .. named, .. check];
    }

    private static uint Check(byte[] content)
    {
        uint sum = uint.MaxValue;

        foreach (byte value in content)
        {
            sum ^= value;

            for (int bit = 0; bit < 8; bit++)
            {
                sum = (sum & 1) == 0 ? sum >> 1 : (sum >> 1) ^ 0xEDB88320;
            }
        }

        return ~sum;
    }
}
