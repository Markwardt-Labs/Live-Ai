namespace Markwardt.LiveAi.Tests.Unit;

public sealed class IgnoreRulesTests
{
    [Theory]
    [InlineData("a.log", "a.log", true)]
    [InlineData("a.log", "deep/a.log", true)]
    [InlineData("a.log", "a.logs", false)]
    [InlineData("*.log", "deep/x.log", true)]
    [InlineData("*.log", "x.log.txt", false)]
    [InlineData("*", "anything", true)]
    [InlineData("/a.log", "a.log", true)]
    [InlineData("/a.log", "deep/a.log", false)]
    [InlineData("deep/a.log", "deep/a.log", true)]
    [InlineData("deep/a.log", "other/deep/a.log", false)]
    [InlineData("deep/*.log", "deep/x.log", true)]
    [InlineData("deep/*.log", "deep/er/x.log", false)]
    [InlineData("**/a.log", "a.log", true)]
    [InlineData("**/a.log", "x/y/a.log", true)]
    [InlineData("a/**/b", "a/b", true)]
    [InlineData("a/**/b", "a/x/y/b", true)]
    [InlineData("a/**/b", "ab", false)]
    [InlineData("a/**", "a/x/y", true)]
    [InlineData("a/**", "a", false)]
    [InlineData("a**b", "axxb", true)]
    [InlineData("x/a**b", "x/a/b", false)]
    [InlineData("?.c", "a.c", true)]
    [InlineData("?.c", "ab.c", false)]
    [InlineData("[ab].c", "b.c", true)]
    [InlineData("[a-c].c", "b.c", true)]
    [InlineData("[!a-c].c", "b.c", false)]
    [InlineData("[^a-c].c", "d.c", true)]
    [InlineData("x[!y]z", "x/z", false)]
    [InlineData("[]]", "]", true)]
    [InlineData("[a\\]]", "]", true)]
    [InlineData("[[:digit:]].c", "7.c", true)]
    [InlineData("[[:digit:]].c", "a.c", false)]
    [InlineData("[ab", "a", false)]
    [InlineData("\\#a", "#a", true)]
    [InlineData("\\!a", "!a", true)]
    [InlineData("a\\*", "a*", true)]
    [InlineData("a\\*", "ab", false)]
    [InlineData("a  ", "a", true)]
    [InlineData("a\\ ", "a ", true)]
    [InlineData("a\\", "a", false)]
    [InlineData("# a", "# a", false)]
    [InlineData("", "a", false)]
    [InlineData("/", "a", false)]
    [InlineData("**//", "a", false)]
    [InlineData("***/a", "x/y/a", true)]
    [InlineData("x/a**b", "x/aZ/b", false)]
    [InlineData("b**/*", "b", true)]
    [InlineData("[b-a]", "b", true)]
    [InlineData("[b-a]", "a", false)]
    [InlineData("a\r", "a", true)]
    [InlineData("\uFEFFa", "a", true)]
    [InlineData("a.(b)+", "a.(b)+", true)]
    public void APattern_LeavesOutWhatGitWould(string pattern, string path, bool expected)
        => Assert.Equal(expected, new IgnoreRules().With(string.Empty, pattern).Ignores(path, false));

    [Fact]
    public void APatternWithASlashAtItsEnd_LeavesOutFoldersOnly()
    {
        IIgnoreRules rules = new IgnoreRules().With(string.Empty, "build/");

        Assert.True(rules.Ignores("deep/build", true));
        Assert.False(rules.Ignores("deep/build", false));
    }

    [Fact]
    public void TheLastRuleDecides_AndOneOfAFileDeeperDownBeforeThoseAbove()
    {
        IIgnoreRules top = new IgnoreRules().With(string.Empty, "*.log\n!keep.log\nkeep.*\n!kept.log");
        IIgnoreRules deep = top.With("a/b", "!x.log\n/y.txt");

        Assert.True(top.Ignores("keep.log", false));
        Assert.False(top.Ignores("kept.log", false));
        Assert.False(deep.Ignores("a/b/x.log", false));
        Assert.True(deep.Ignores("a/b/z.log", false));
        Assert.True(deep.Ignores("a/b/y.txt", false));
        Assert.False(deep.Ignores("a/b/c/y.txt", false));
    }

    [Fact]
    public void AFolderGivenWithASlashAtItsEnd_HoldsTheRulesOfItsFile()
        => Assert.True(new IgnoreRules().With("/", "/top").Ignores("/top", false));

    [Fact]
    public void AFileWithoutRules_AddsNothing()
    {
        IIgnoreRules rules = new IgnoreRules();

        Assert.Same(rules, rules.With(string.Empty, "# nothing\n\n"));
    }

    [Fact]
    public void APatternMadeToTakeLong_StillMatchesAtOnce()
        => Assert.False(new IgnoreRules().With(string.Empty, string.Concat(Enumerable.Repeat("*a", 100)) + "*b").Ignores(new string('a', 10000), false));
}
