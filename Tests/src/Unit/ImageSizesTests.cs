namespace Markwardt.LiveAi.Tests.Unit;

public sealed class ImageSizesTests
{
    private byte[] Jpeg(int width, int height, int? orientation = null)
    {
        byte[] exif = orientation is { } turned
            ? [0xFF, 0xE1, 0, 34, .. "Exif\0\0"u8, .. "II"u8, 42, 0, 8, 0, 0, 0, 1, 0, 0x12, 0x01, 3, 0, 1, 0, 0, 0, (byte)turned, 0, 0, 0, 0, 0, 0, 0]
            : [];
        return [0xFF, 0xD8, .. exif, 0xFF, 0xC0, 0, 11, 8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 1, 1, 0x11, 0];
    }

    private byte[] WebP(string kind, params byte[] content)
        => [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBP"u8, .. Encoding.ASCII.GetBytes(kind), 10, 0, 0, 0, .. content];

    [Fact]
    public void ReadImageSize_ReadsAPng()
        => Assert.Equal((640, 480), ((ReadOnlyMemory<byte>)TestImages.Png(640, 480)).ReadImageSize());

    [Theory]
    [InlineData(null, 640, 480)]
    [InlineData(1, 640, 480)]
    [InlineData(6, 480, 640)]
    [InlineData(8, 480, 640)]
    public void ReadImageSize_ReadsAJpegAsItIsShown(int? orientation, int width, int height)
        => Assert.Equal((width, height), ((ReadOnlyMemory<byte>)Jpeg(640, 480, orientation)).ReadImageSize());

    [Fact]
    public void ReadImageSize_ReadsEachKindOfWebP()
    {
        ReadOnlyMemory<byte> extended = WebP("VP8X", 0, 0, 0, 0, 0x7F, 0x02, 0, 0xDF, 0x01, 0);
        ReadOnlyMemory<byte> lossless = WebP("VP8L", 0x2F, 0x7F, 0xC2, 0x77, 0, 0, 0, 0, 0, 0);
        ReadOnlyMemory<byte> lossy = WebP("VP8 ", 0, 0, 0, 0x9D, 0x01, 0x2A, 0x80, 0x02, 0xE0, 0x01);

        Assert.Equal([(640, 480), (640, 480), (640, 480)], [extended.ReadImageSize(), lossless.ReadImageSize(), lossy.ReadImageSize()]);
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3 })]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 })]
    [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38 })]
    public void ReadImageSize_GivesNoneForWhatDoesNotTellIt(byte[] content)
        => Assert.Null(((ReadOnlyMemory<byte>)content).ReadImageSize());
}
