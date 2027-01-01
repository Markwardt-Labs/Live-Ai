#:project ../../Core/Core.csproj
#:property PublishAot=true
#:property TreatWarningsAsErrors=true
#:property InvariantGlobalization=true

// An application without reflection, which Scripts/Ahead.cs publishes ahead of time and runs. It goes through what the
// library reads and writes as JSON: typed requests, tools, the tool server, a tool's messages and stored sessions.

using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Markwardt.LiveAi;
using Markwardt.LiveAi.Testing;

if (RuntimeFeature.IsDynamicCodeSupported)
{
    Console.Error.WriteLine("This is only a check when it is published ahead of time: dotnet run Scripts/Ahead.cs");
    return 1;
}

string folder = Directory.CreateTempSubdirectory("liveai-ahead-").FullName;

try
{
    await Typed();
    await Real(folder);
}
finally
{
    Directory.Delete(folder, true);
}

Console.WriteLine("Everything works ahead of time.");
return 0;

void Check(string what, bool isRight)
{
    Console.WriteLine($"{(isRight ? "ok  " : "FAIL")} {what}");

    if (!isRight)
    {
        throw new InvalidOperationException(what);
    }
}

PromptTool Weigher()
    => PromptTool.Create("weigh", "Weighs a thing.", AheadJson.Default.Thing, AheadJson.Default.Weight, (thing, call, _) =>
    {
        call.Output.Report($"weighing {thing.Name}");
        return Task.FromResult(new Weight(thing.Count * 2, Level.High));
    });

async Task Typed()
{
    await using FakePromptSession session = new();
    session.Reply(new Weight(4, Level.Low), AheadJson.Default.Weight).Reply("""{"value":["a"]}""").Reply("plain");
    session.Transient.Tools.Add(Weigher());

    Check("a typed answer", await session.Request(new Thing("box", 2), AheadJson.Default.Thing, AheadJson.Default.Weight) == new Weight(4, Level.Low));
    Check("a typed input", session.Prompts[0].Text == """{"name":"box","count":2}""");
    string schema = session.Prompts[0].Schema!.Value.GetRawText();
    Check("a schema with what the attributes say", schema.Contains("In grams.", StringComparison.Ordinal) && schema.Contains("\"maximum\":1000", StringComparison.Ordinal) && schema.Contains("\"High\"", StringComparison.Ordinal));
    PromptRequestOptions allowed = new() { AllowedValues = new Dictionary<string, IReadOnlyList<string>> { [string.Empty] = ["a", "b"] } };
    Check("a list limited to values", (await session.Request("pick", AheadJson.Default.ListString, allowed)) is ["a"]);
    Check("a text", await session.Request("say") == "plain");
    await using FakePrompter prompter = new() { OnCreate = made => made.Reply(new Weight(4, Level.Low), AheadJson.Default.Weight) };
    Check("a typed question", (await prompter.Ask(new ClaudeSetup(), "weigh", AheadJson.Default.Weight)).Value == new Weight(4, Level.Low));
    Check("a tool", (await session.CallTool("weigh", """{"name":"box","count":3}""")).Text == """{"grams":6,"level":"High"}""");
    Check("arguments that do not fit", (await session.CallTool("weigh", """{"name":"box","count":"x"}""")).IsError);
}

async Task Real(string folder)
{
    string command = Path.Combine(folder, "claude");
    await File.WriteAllTextAsync(command, """
        #!/bin/sh
        if [ "$1" = "--version" ]; then echo '2.1.358 (Claude Code)'; exit 0; fi
        while [ $# -gt 0 ]; do
          case "$1" in --mcp-config) config=$2; shift;; esac
          shift
        done
        mkdir -p "$CLAUDE_CONFIG_DIR/projects/p"
        : > "$CLAUDE_CONFIG_DIR/projects/p/s1.jsonl"
        url=$(sed -n 's/.*"url": *"\([^"]*\)".*/\1/p' "$config" | head -n 1)
        while IFS= read -r line; do
          case "$line" in
          *'"type":"control_request"'*)
            id=$(printf '%s' "$line" | sed -n 's/.*"request_id":"\([^"]*\)".*/\1/p')
            echo "{\"type\":\"control_response\",\"response\":{\"subtype\":\"success\",\"request_id\":\"$id\",\"response\":{}}}";;
          *'"type":"user"'*)
            echo '{"type":"assistant","session_id":"s1","message":{"content":[{"type":"tool_use","id":"t1","name":"mcp__liveai__weigh","input":{"name":"box","count":1}}]}}'
            given=$(curl -s -H "Authorization: Bearer $LIVEAI_TOOLS_TOKEN" -H 'Content-Type: application/json' -d '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"weigh","arguments":{"name":"box","count":1},"_meta":{"claudecode/toolUseId":"t1"}}}' "$url" | sed 's/.*"text":"\(.*\)"}\].*/\1/')
            echo "{\"type\":\"user\",\"session_id\":\"s1\",\"message\":{\"content\":[{\"type\":\"tool_result\",\"tool_use_id\":\"t1\",\"content\":\"$given\"}]}}"
            echo "{\"type\":\"assistant\",\"session_id\":\"s1\",\"message\":{\"content\":[{\"type\":\"text\",\"text\":\"$given\"}]}}"
            echo '{"type":"result","is_error":false,"session_id":"s1"}';;
          esac
        done
        """);

    if (!OperatingSystem.IsWindows())
    {
        File.SetUnixFileMode(command, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    string data = Path.Combine(folder, "data");
    string workspace = Directory.CreateDirectory(Path.Combine(folder, "project")).FullName;
    PromptEnvironment environment = new() { ClaudeCommand = command, ClaudeConfigFolder = Directory.CreateDirectory(Path.Combine(folder, "config")).FullName };
    Prompter prompter = new(data, environment: environment);
    string id;

    await using (IPromptSession session = await prompter.Create(new ClaudeSetup { WorkspacePath = workspace, ApiKey = "sk-ant-fake" }))
    {
        id = session.Id;
        List<PromptEvent> events = [];
        using IDisposable watching = session.Watch(events.Add);
        session.Transient.Tools.Add(Weigher());
        session.Configuration.Model = PromptCapability.Strong;
        session.Configuration.Effort = PromptEffort.Low;
        session.Configuration.IsWebAllowed = true;
        session.Configuration.Helpers = [new PromptHelper { Name = "little", Description = "For small things.", Setup = new LocalSetup(), Effort = PromptEffort.High }];

        Check("a prompt through the tool and the tool server", await session.Request("weigh it") == """{"grams":2,"level":"High"}""");
        Check("what a tool puts out", events.OfType<PromptToolOutputEvent>().SingleOrDefault() is { CallId: "t1", Text: "weighing box" });
    }

    Prompter later = new(data, environment: environment);
    await using IPromptSession loaded = await later.Load(id);
    Check("a stored session", loaded.Configuration.Model == PromptCapability.Strong && loaded.Configuration.Effort == PromptEffort.Low && loaded.Configuration.IsWebAllowed);
    Check("a stored helper", loaded.Configuration.Helpers is [{ Name: "little", Setup: LocalSetup } helper] && helper.Effort == PromptEffort.High);
    Check("the list of sessions", (await later.List()).Single().Id == id);
}

internal enum Level
{
    Low,
    High
}

internal sealed record Thing(string Name, [property: Range(1, 1000)] int Count);

internal sealed record Weight([property: Description("In grams."), Range(0, 1000)] int Grams, Level Level);

[JsonSerializable(typeof(Thing))]
[JsonSerializable(typeof(Weight))]
[JsonSerializable(typeof(List<string>))]
internal sealed partial class AheadJson : JsonSerializerContext
{
}
