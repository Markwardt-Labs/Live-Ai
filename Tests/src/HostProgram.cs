namespace Markwardt.LiveAi.Tests;

/// <summary>
/// An application that uses the library, run as a process of its own so that a test can kill it in the middle of a prompt: <c>dotnet Markwardt.LiveAi.Tests.dll &lt;file&gt;</c>, where the file holds a <see cref="HostedSession" />.
/// </summary>
public static class HostProgram
{
    public static async Task Main(string[] args)
    {
        if (args[0] == "copilot-stand-in")
        {
            await new CopilotStandInServer(args[1]).Serve();
            return;
        }

        HostedSession hosted = JsonSerializer.Deserialize<HostedSession>(await File.ReadAllTextAsync(args[0]))!;
        IPromptEngine engine = hosted.IsInstalled ? InstalledTool.MakeEngine(hosted.Provider, hosted.Command, hosted.State, hosted.Model!) : hosted.Provider switch
        {
            PromptProvider.Claude => new ClaudeEngine(hosted.Command, hosted.State),
            PromptProvider.Codex => new CodexEngine(hosted.Command, hosted.State),
            PromptProvider.Copilot => new CopilotEngine(hosted.Command, hosted.State),
            _ => OpenCodeStandIn.MakeEngine(hosted.Command)
        };

        Prompter prompter = TestServices.MakePrompter(_ => engine, hosted.Data, new RecordingToolHost());
        IPromptSession session = await prompter.Create(hosted.Setup);
        session.Transient.Tools.Add(PromptTool.Create<Input, string>("gate", "Waits.", async (_, cancellation) =>
        {
            await File.WriteAllTextAsync(hosted.Busy, string.Empty, cancellation);
            await Task.Delay(Timeout.Infinite, cancellation);
            return string.Empty;
        }));

        // Ends by itself after a while, so that a test that fails does not leave it behind.
        await session.Request("mk-hold-host").WaitAsync(TimeSpan.FromMinutes(2));
    }

    private sealed record Input;
}
