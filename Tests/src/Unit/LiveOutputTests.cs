namespace Markwardt.LiveAi.Tests.Unit;

public sealed class LiveOutputTests
{
    private readonly ManualTime time = new();

    private readonly List<string> pieces = [];

    private LiveOutput Open()
    {
        LiveOutput output = new(time, pieces.Add);
        output.Open();
        return output;
    }

    [Fact]
    public void WhatComesFast_IsGatheredIntoOnePieceEachInterval()
    {
        using LiveOutput output = Open();

        output.Report("a");
        output.Report("b");
        output.Report("c");
        Assert.Equal(["a"], pieces);
        time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(["a", "bc"], pieces);
        time.Advance(TimeSpan.FromSeconds(1));
        output.Report("d");

        Assert.Equal(["a", "bc", "d"], pieces);
    }

    [Fact]
    public void TheEnd_PassesOnWhatIsLeftAndDropsWhatComesLater()
    {
        LiveOutput output = Open();
        output.Report("a");
        output.Report("b");

        output.Dispose();
        output.Report("c");
        time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(["a", "b"], pieces);
    }

    [Fact]
    public void WhatComesBeforeItIsOpened_IsHeld()
    {
        LiveOutput output = new(time, pieces.Add);
        output.Report("a");
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(pieces);

        output.Open();

        Assert.Equal(["a"], pieces);
    }

    [Fact]
    public void WhatIsNeverOpened_IsNotPassedOn()
    {
        LiveOutput output = new(time, pieces.Add);
        output.Report("a");

        output.Dispose();

        Assert.Empty(pieces);
    }

    [Fact]
    public void ALongPiece_KeepsItsStartAndEndAndSaysWhatIsMissing()
    {
        using LiveOutput output = Open();

        output.Report(new string('a', 6000) + new string('b', 6000));

        Assert.Equal($"{new string('a', 4096)}\n[... 3808 characters left out ...]\n{new string('b', 4096)}", Assert.Single(pieces));
    }

    [Fact]
    public void ACharacterOfTwoHalves_IsNeverSplit()
    {
        using LiveOutput output = Open();

        output.Report("a\ud83d");
        output.Report("\ude00b");
        time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(["a", "\ud83d\ude00b"], pieces);
    }
}
