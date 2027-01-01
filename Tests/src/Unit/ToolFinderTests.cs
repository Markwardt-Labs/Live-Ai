namespace Markwardt.LiveAi.Tests.Unit;

public sealed class ToolFinderTests : IDisposable
{
    private readonly TempFolder temp = new();

    public void Dispose()
        => temp.Dispose();

    private string Program(string folder, string name)
    {
        Directory.CreateDirectory(temp.Combine(folder));
        return temp.Script(Path.Combine(folder, name), "exit 0", false);
    }

    [Theory]
    [InlineData(PromptProvider.Claude, ".local/bin", "claude")]
    [InlineData(PromptProvider.Claude, ".claude/local", "claude")]
    [InlineData(PromptProvider.Codex, ".local/bin", "codex")]
    [InlineData(PromptProvider.Codex, "chosen", "codex")]
    [InlineData(PromptProvider.Copilot, ".local/bin", "copilot")]
    [InlineData(PromptProvider.Local, ".opencode/bin", "opencode")]
    public void Find_LooksWhereTheInstallersPutIt(PromptProvider provider, string folder, string name)
    {
        string path = Program(folder, name);

        Assert.Equal(path, new ToolFinder(temp.Path, variable => variable == "CODEX_INSTALL_DIR" ? temp.Combine("chosen") : null).Find(provider, "liveai-not-there"));
    }

    [Theory]
    [InlineData(PromptProvider.Codex, "local/Programs/OpenAI/Codex/bin", "codex.exe")]
    [InlineData(PromptProvider.Copilot, "local/Microsoft/WinGet/Links", "copilot.exe")]
    [InlineData(PromptProvider.Local, "roaming/npm", "opencode.cmd")]
    public void Find_LooksWhereTheInstallersOfWindowsPutIt(PromptProvider provider, string folder, string name)
    {
        string path = Program(folder, name);

        Assert.Equal(path, new ToolFinder(temp.Path, variable => variable switch { "LOCALAPPDATA" => temp.Combine("local"), "APPDATA" => temp.Combine("roaming"), _ => null }, true).Find(provider, "liveai-not-there"));
    }

    [Fact]
    public void Find_TakesTheCommandOfTheEnvironmentFirst()
    {
        Program(".local/bin", "claude");
        string own = Program("own", "my-claude");

        Assert.Equal(own, new ToolFinder(temp.Path).Find(PromptProvider.Claude, own));
    }
}
