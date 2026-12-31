namespace Markwardt.LiveAi.Tests.Unit;

public sealed class CopilotHomeTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly ICopilotHome homes = new CopilotHome();

    public void Dispose()
        => temp.Dispose();

    [Fact]
    public void Prepare_CopiesTheSignInAndNoneOfTheSettings()
    {
        File.WriteAllText(temp.Combine("config.json"), "// a comment\n{\"loggedInUsers\":[{\"login\":\"someone\"}],\"lastLoggedInUser\":{\"login\":\"someone\"},\"trustedFolders\":[\"/\"]}");

        string home = homes.Prepare(temp.Path);

        JsonObject written = JsonNode.Parse(File.ReadAllText(Path.Combine(home, "config.json")))!.AsObject();
        Assert.Equal(["lastLoggedInUser", "loggedInUsers"], written.Select(entry => entry.Key).Order(StringComparer.Ordinal));

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(home, "config.json")));
        }
    }

    [Fact]
    public void Prepare_RemovesWhatCopilotWouldLoadToolsOrInstructionsFrom()
    {
        string home = homes.Folder(temp.Path);
        Directory.CreateDirectory(Path.Combine(home, "hooks"));
        File.WriteAllText(Path.Combine(home, "mcp-config.json"), "{}");
        File.WriteAllText(Path.Combine(home, "copilot-instructions.md"), "rules");
        Directory.CreateDirectory(Path.Combine(home, "session-state"));

        homes.Prepare(temp.Path);

        Assert.False(Directory.Exists(Path.Combine(home, "hooks")));
        Assert.False(File.Exists(Path.Combine(home, "mcp-config.json")));
        Assert.False(File.Exists(Path.Combine(home, "copilot-instructions.md")));
        Assert.True(Directory.Exists(Path.Combine(home, "session-state")));
    }

    [Fact]
    public void Prepare_WithoutASignInWritesNone()
        => Assert.False(File.Exists(Path.Combine(homes.Prepare(temp.Path), "config.json")));
}
