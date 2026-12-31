namespace Markwardt.LiveAi.Tests.Unit;

public sealed class ShellOutputTests
{
    private readonly ShellOutput output = new(20, 30, 40);

    private void Add(int from, int to)
    {
        for (int number = from; number <= to; number++)
        {
            output.Add($"line{number:D4}");
        }
    }

    [Fact]
    public void OutputThatFits_IsKeptWhole()
    {
        Add(1, 5);

        Assert.False(output.IsCut);
        Assert.Equal("line0001\nline0002\nline0003\nline0004\nline0005", output.Tail(10));
    }

    [Fact]
    public void LongOutput_KeepsTheStartAndARollingEnd()
    {
        Add(1, 100);

        Assert.True(output.IsCut);
        Assert.Equal(["line0001", "line0002", "[... 95 lines (855 characters) left out ...]", "line0098", "line0099", "line0100"], output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal("line0099\nline0100", output.Tail(2));
        Assert.Equal("[... 95 lines (855 characters) left out ...]\nline0098\nline0099\nline0100", output.Tail(10));

        Add(101, 101);

        Assert.Equal("line0101", output.Tail(1));
    }

    [Fact]
    public void ALineThatIsStillWritten_IsShownInItsLatestState()
    {
        ShellLine line = output.Begin();

        output.Write(line, "10%\r");
        Assert.Equal("10%", output.Tail(5));
        output.Write(line, "20%");
        Assert.Equal("20%", output.Tail(5));
        output.Write(line, "\r");
        output.Write(line, "\n");
        output.End(line);

        Assert.Equal("20%", output.Tail(5));
        Assert.Equal($"20%{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void ALongLine_LosesItsMiddle()
    {
        output.Add($"{new string('a', 100)}{new string('b', 100)}");

        Assert.Equal($"{new string('a', 30)}[... 160 characters left out ...]{new string('b', 10)}", output.Tail(1));
    }
}
