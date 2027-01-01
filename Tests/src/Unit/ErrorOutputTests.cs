namespace Markwardt.LiveAi.Tests.Unit;

public sealed class ErrorOutputTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    [InlineData(64 * 1024)]
    [InlineData(1_000_000)]
    public async Task ReadTail_KeepsOnlyTheEnd(int length)
    {
        string text = string.Concat(Enumerable.Range(0, (length / 8) + 1).Select(number => number.ToString("D8", CultureInfo.InvariantCulture)))[..length];
        using StreamReader reader = new(new MemoryStream(Encoding.UTF8.GetBytes(text)));

        Assert.Equal(text[Math.Max(0, length - (64 * 1024))..], await reader.ReadTail());
    }
}
