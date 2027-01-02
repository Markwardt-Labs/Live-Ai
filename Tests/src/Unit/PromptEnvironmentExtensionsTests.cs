namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptEnvironmentExtensionsTests
{
    [Fact]
    public void AServerCanHaveItsOwnNumberOfPrompts()
    {
        PromptEnvironment environment = new() { LocalPrompts = 2, LocalServerPrompts = new Dictionary<Uri, int> { [new Uri("http://big:11434/")] = 5 } };

        Assert.Equal(5, environment.PromptsOn(new Uri("http://big:11434")));
        Assert.Equal(2, environment.PromptsOn(new Uri("http://small:11434")));
        Assert.Contains("http://big:11434/: 5", environment.ToString());
    }

    [Fact]
    public void AddressesOfOneHostAndPort_ShareTheSmallestNumber()
    {
        PromptEnvironment environment = new() { LocalServerPrompts = new Dictionary<Uri, int> { [new Uri("http://big:11434/a")] = 5, [new Uri("http://big:11434/b")] = 3 } };

        Assert.Equal(3, environment.PromptsOn(new Uri("http://big:11434/a")));
        Assert.Equal(3, environment.PromptsOn(new Uri("http://big:11434")));
    }

    [Fact]
    public void NumbersThatCannotBe_AreRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PromptEnvironment { LocalServerPrompts = new Dictionary<Uri, int> { [new Uri("http://big:11434")] = 0 } });
        Assert.Throws<ArgumentOutOfRangeException>(() => new PromptEnvironment { LocalServerStartLimit = TimeSpan.Zero });
    }
}
