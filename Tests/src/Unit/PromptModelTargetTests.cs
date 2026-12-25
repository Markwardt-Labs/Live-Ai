namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptModelTargetTests
{
    [Fact]
    public void ACapability_ConvertsToAGeneralTarget()
    {
        PromptModelTarget target = PromptCapability.Strong;

        Assert.Equal(PromptModelTarget.Capable(PromptCapability.Strong), target);
        Assert.Equal((PromptCapability.Strong, null, null), (target.Capability, target.Name, target.Version));
        Assert.Equal("Strong capability", target.ToString());
    }

    [Theory]
    [InlineData("opus", PromptCapability.Strong)]
    [InlineData("claude-haiku-5", PromptCapability.Fast)]
    [InlineData("sol", PromptCapability.Max)]
    [InlineData("mystery", PromptCapability.Balanced)]
    public void Named_WithoutAFallback_FallsBackToTheCapabilityTheNameImplies(string name, PromptCapability expected)
        => Assert.Equal(expected, PromptModelTarget.Named(name).Capability);

    [Fact]
    public void Named_TrimsTheNameAndTheVersionAndKeepsTheFallback()
    {
        PromptModelTarget target = PromptModelTarget.Named(" opus ", " 5.6 ", PromptCapability.Max);

        Assert.Equal(("opus", "5.6", PromptCapability.Max), (target.Name, target.Version, target.Capability));
        Assert.Equal("opus 5.6", target.ToString());
        Assert.Null(PromptModelTarget.Named("opus", " ").Version);
    }

    [Fact]
    public void ValuesThatAreNotAllowed_Throw()
    {
        Assert.Throws<ArgumentException>(() => PromptModelTarget.Named(" "));
        Assert.Throws<ArgumentOutOfRangeException>(() => PromptModelTarget.Capable((PromptCapability)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => PromptModelTarget.Named("opus", fallback: (PromptCapability)99));
    }

    [Fact]
    public void AnEffort_ConvertsToAGeneralTarget()
    {
        PromptEffortTarget target = PromptEffort.Max;

        Assert.Equal(PromptEffortTarget.At(PromptEffort.Max), target);
        Assert.Equal((PromptEffort.Max, null), (target.Effort, target.Level));
        Assert.Equal("Max effort", target.ToString());
    }

    [Fact]
    public void ANamedEffort_HasOnlyItsLevel()
    {
        PromptEffortTarget target = PromptEffortTarget.Named(" xhigh ");

        Assert.Equal((null, "xhigh"), (target.Effort, target.Level));
        Assert.Equal("xhigh", target.ToString());
        Assert.Throws<ArgumentException>(() => PromptEffortTarget.Named(" "));
        Assert.Throws<ArgumentOutOfRangeException>(() => PromptEffortTarget.At((PromptEffort)99));
    }
}
