#:package Markwardt.ScriptUtilities@0.2.0
#:property TreatWarningsAsErrors=true

// Records what passes between the library and the installed tools (claude, codex, opencode, copilot) into Tests/Transcripts,
// which the tests replay. Run it by hand from the repository root after a tool was updated:
//
//   dotnet run Scripts/Record.cs -- --fake             a model on this computer and a home of its own: no account
//   dotnet run Scripts/Record.cs                       the tools as you are signed in, which uses your accounts
//
// Name tools (claude codex opencode copilot) to record only those. A real run records only what a real model can be
// asked to do, and leaves the other transcripts as they are. OpenCode then needs a local model;
// LIVEAI_RECORD_MODEL names a model when the default will not do (with one tool named).

using Markwardt.ScriptUtilities;

string[] known = ["claude", "codex", "opencode", "copilot"];
bool fake = args.Contains("--fake");
string[] tools = [.. args.Where(argument => argument != "--fake")];

if (tools.Except(known).Any())
{
    Script.Error($"Usage: dotnet run Scripts/Record.cs -- [--fake] [{string.Join("] [", known)}]");
    return 1;
}

if (!fake && await Script.Query("This sends prompts with your signed in accounts. Type yes to go on") != "yes")
{
    return 1;
}

Environment.SetEnvironmentVariable("LIVEAI_RECORD", Path.GetFullPath(Path.Combine("Tests", "Transcripts")));
Environment.SetEnvironmentVariable("LIVEAI_RECORD_REAL", fake ? "0" : "1");
Environment.SetEnvironmentVariable("LIVEAI_RECORD_TOOLS", string.Join(',', tools));

if ((await Script.Run("dotnet", "test", "Tests/Tests.csproj", "--filter", "FullyQualifiedName~TranscriptTests.Record")).IsFailure)
{
    return 1;
}

Script.Log("Recorded. Look over the changes to Tests/Transcripts before committing them.");
return 0;
