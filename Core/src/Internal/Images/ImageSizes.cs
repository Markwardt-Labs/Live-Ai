namespace Markwardt.LiveAi;

/// <summary>
/// Reads the size of an image from its header.
/// </summary>
internal static class ImageSizes
{
    extension(ReadOnlyMemory<byte> content)
    {
        /// <summary>
        /// Reads the size of a PNG, JPEG or WebP image as it is shown, so a JPEG that says it is to be turned on its side has its sides swapped.
        /// </summary>
        /// <returns>The size in pixels, or <see langword="null" /> when the content does not tell it.</returns>
        public (int Width, int Height)? ReadImageSize()
        {
            ReadOnlySpan<byte> data = content.Span;

            if (data.Length >= 24 && data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]))
            {
                return Positive(BinaryPrimitives.ReadInt32BigEndian(data[16..]), BinaryPrimitives.ReadInt32BigEndian(data[20..]));
            }

            if (data.Length >= 30 && data.StartsWith("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8))
            {
                return ReadWebP(data);
            }

            return data.Length >= 4 && data[0] == 0xFF && data[1] == 0xD8 ? ReadJpeg(data) : null;
        }
    }

    private static (int Width, int Height)? Positive(int width, int height)
        => width > 0 && height > 0 ? (width, height) : null;

    private static (int Width, int Height)? ReadWebP(ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<byte> kind = data[12..16];

        if (kind.SequenceEqual("VP8X"u8))
        {
            return Positive((data[24] | (data[25] << 8) | (data[26] << 16)) + 1, (data[27] | (data[28] << 8) | (data[29] << 16)) + 1);
        }

        if (kind.SequenceEqual("VP8L"u8))
        {
            uint bits = BinaryPrimitives.ReadUInt32LittleEndian(data[21..]);
            return Positive((int)(bits & 0x3FFF) + 1, (int)((bits >> 14) & 0x3FFF) + 1);
        }

        return kind.SequenceEqual("VP8 "u8) ? Positive(BinaryPrimitives.ReadUInt16LittleEndian(data[26..]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(data[28..]) & 0x3FFF) : null;
    }

    private static (int Width, int Height)? ReadJpeg(ReadOnlySpan<byte> data)
    {
        bool isOnItsSide = false;
        int position = 2;

        while (position + 4 <= data.Length && data[position] == 0xFF)
        {
            byte marker = data[position + 1];

            if (marker == 0xFF)
            {
                position++;
                continue;
            }

            int length = BinaryPrimitives.ReadUInt16BigEndian(data[(position + 2)..]);

            if (length < 2 || position + 2 + length > data.Length)
            {
                return null;
            }

            ReadOnlySpan<byte> segment = data.Slice(position + 4, length - 2);

            // The start of frame markers, which the three others in their range are not.
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                if (segment.Length < 5)
                {
                    return null;
                }

                int height = BinaryPrimitives.ReadUInt16BigEndian(segment[1..]);
                int width = BinaryPrimitives.ReadUInt16BigEndian(segment[3..]);
                return isOnItsSide ? Positive(height, width) : Positive(width, height);
            }

            if (marker == 0xE1 && segment.StartsWith("Exif\0\0"u8))
            {
                isOnItsSide = ReadOrientation(segment[6..]) is >= 5 and <= 8;
            }

            position += 2 + length;
        }

        return null;
    }

    private static int ReadOrientation(ReadOnlySpan<byte> tiff)
    {
        if (tiff.Length < 8)
        {
            return 1;
        }

        bool isLittle = tiff[0] == (byte)'I';
        uint start = isLittle ? BinaryPrimitives.ReadUInt32LittleEndian(tiff[4..]) : BinaryPrimitives.ReadUInt32BigEndian(tiff[4..]);

        if (start > tiff.Length - 2)
        {
            return 1;
        }

        int offset = (int)start;
        int count = isLittle ? BinaryPrimitives.ReadUInt16LittleEndian(tiff[offset..]) : BinaryPrimitives.ReadUInt16BigEndian(tiff[offset..]);

        for (int entry = offset + 2; count > 0 && entry + 12 <= tiff.Length; entry += 12, count--)
        {
            if ((isLittle ? BinaryPrimitives.ReadUInt16LittleEndian(tiff[entry..]) : BinaryPrimitives.ReadUInt16BigEndian(tiff[entry..])) == 0x0112)
            {
                return isLittle ? BinaryPrimitives.ReadUInt16LittleEndian(tiff[(entry + 8)..]) : BinaryPrimitives.ReadUInt16BigEndian(tiff[(entry + 8)..]);
            }
        }

        return 1;
    }
}
