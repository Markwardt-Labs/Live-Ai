namespace Markwardt.LiveAi.Tests;

/// <summary>
/// Makes images that say their size.
/// </summary>
internal static class TestImages
{
    /// <summary>
    /// Makes the start of a PNG, which is as much of it as the size is read from.
    /// </summary>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    /// <returns>The content.</returns>
    public static byte[] Png(int width, int height)
    {
        byte[] content = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 0, 0, 0, 0, 0, 0, 0, 0];
        BinaryPrimitives.WriteInt32BigEndian(content.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(content.AsSpan(20), height);
        return content;
    }
}
