namespace Markwardt.LiveAi.Tests.Unit;

public sealed class ResultLimitTests
{
    private readonly ResultLimit limit = new();

    [Fact]
    public void AResultWithinTheLimit_IsLeftAsItIs()
    {
        string text = new('a', limit.Characters);

        Assert.Same(text, limit.Cut(text));
    }

    [Fact]
    public void ALongerResult_KeepsItsStartAndEnd()
    {
        string cut = limit.Cut($"start{new string('a', limit.Characters)}end");

        Assert.StartsWith("startaaa", cut);
        Assert.EndsWith("aaaend", cut);
        Assert.Contains("[... 8 characters left out ...]", cut);
        Assert.True(cut.Length < limit.ToolCharacters);
    }
}
