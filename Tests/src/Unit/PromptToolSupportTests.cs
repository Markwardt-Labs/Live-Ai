namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptToolSupportTests
{
    private readonly PromptToolSupport support = new() { Lowest = new(1, 2, 0), Tested = new(1, 4, 0), Broken = [new(1, 3, 0)] };

    [Theory]
    [InlineData("1.2.0")]
    [InlineData("1.4.0")]
    [InlineData("2.0.0")]
    public void SupportedAndNewerVersionsAreNotRefused(string version)
        => Assert.Null(support.Refusal("Tool", new Version(version)));

    [Fact]
    public void OlderVersionIsRefused()
        => Assert.Equal("Tool 1.1.9 is not supported: version 1.2.0 or newer is needed.", support.Refusal("Tool", new Version(1, 1, 9)));

    [Fact]
    public void BrokenVersionIsRefused()
        => Assert.Equal("Tool 1.3.0 is known not to work. Install another version (1.4.0 is tested).", support.Refusal("Tool", new Version(1, 3, 0)));
}
