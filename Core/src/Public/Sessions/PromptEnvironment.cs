namespace Markwardt.LiveAi;

/// <summary>
/// How things run in the environment the library is used in, as opposed to what a session is created with: where each tool is and keeps its configuration, the keys and addresses used where a setup has none, the service that makes images, and where commands run. It belongs to the <see cref="IPrompter" />, is replaced with <see cref="IPrompter.Reconfigure" />, and is taken by a session when it is created or loaded, which then keeps it until it is closed. It is not stored with sessions: one that is loaded runs with the environment of the prompter that loads it, so a folder or command that moved with the machine needs no change to them.
/// </summary>
public sealed record PromptEnvironment
{
    /// <summary>
    /// Gets the command that starts Claude Code: <c>claude</c> found on the <c>PATH</c>, or the path of another one.
    /// </summary>
    public string ClaudeCommand { get; init; } = "claude";

    /// <summary>
    /// Gets the folder Claude Code keeps its configuration and sessions in, or <see langword="null" /> for its usual one.
    /// </summary>
    public string? ClaudeConfigFolder { get; init; }

    /// <summary>
    /// Gets the API key that new Claude Code sessions and tests use unless their setup has a key of its own (<see cref="ClaudeSetup.ApiKey" />), or <see langword="null" /> for the subscription already signed in to in <c>claude</c>. It is not stored: a session only notes that it uses it, and takes the one that is here when it is loaded, which fails when there is none.
    /// </summary>
    public string? ClaudeApiKey { get; init; }

    /// <summary>
    /// Gets the address of the API, such as that of a proxy or router, that new Claude Code sessions and tests use unless their setup names one (<see cref="ClaudeSetup.BaseUrl" />), or <see langword="null" /> for the usual one. It is not stored, like the key.
    /// </summary>
    public Uri? ClaudeBaseUrl { get; init; }

    /// <summary>
    /// Gets the command that starts Codex: <c>codex</c> found on the <c>PATH</c>, or the path of another one.
    /// </summary>
    public string CodexCommand { get; init; } = "codex";

    /// <summary>
    /// Gets the folder Codex keeps its configuration and sessions in, or <see langword="null" /> for its usual one.
    /// </summary>
    public string? CodexConfigFolder { get; init; }

    /// <summary>
    /// Gets the API key that new Codex sessions and tests use unless their setup has a key of its own (<see cref="CodexSetup.ApiKey" />), or <see langword="null" /> for the sign in already configured in <c>codex</c>. It is not stored: a session only notes that it uses it, and takes the one that is here when it is loaded, which fails when there is none.
    /// </summary>
    public string? CodexApiKey { get; init; }

    /// <summary>
    /// Gets the address of the API, such as that of a proxy or router, that new Codex sessions and tests use unless their setup names one (<see cref="CodexSetup.BaseUrl" />), or <see langword="null" /> for the usual one. It is not stored, like the key.
    /// </summary>
    public Uri? CodexBaseUrl { get; init; }

    /// <summary>
    /// Gets the command that starts GitHub Copilot.
    /// </summary>
    public string CopilotCommand { get; init; } = "copilot";

    /// <summary>
    /// Gets the folder GitHub Copilot keeps its state in, or <see langword="null" /> for <c>COPILOT_HOME</c> or <c>.copilot</c> in the user's home folder. The library runs Copilot with a folder of its own inside it (<c>liveai</c>), which knows the accounts of the sign in and none of the user's settings, and holds the conversations.
    /// </summary>
    public string? CopilotConfigFolder { get; init; }

    /// <summary>
    /// Gets the GitHub token a Copilot session without one of its own uses, or <see langword="null" /> for Copilot's sign in. It is not stored, like the other keys.
    /// </summary>
    public string? CopilotApiKey { get; init; }

    /// <summary>
    /// Gets the command that starts OpenCode, the tool that runs the local models: <c>opencode</c> found on the <c>PATH</c>, or the path of another one.
    /// </summary>
    public string LocalCommand { get; init; } = "opencode";

    /// <summary>
    /// Gets how many prompts the sessions of this prompter run at once on each local server, one by default, as most of them share one graphics card between what they run and answer everything slowly or not at all when there is too much. Those beyond it wait in the order they came, which a <see cref="PromptWaitingEvent" /> says. A prompt gives up its place while one of its tools waits for other work or for the user, and has it back ahead of the others before the tool answers. It is read whenever a place is given out.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The number is not positive.</exception>
    public int LocalPrompts
    {
        get;
        init => field = value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "At least one prompt has to run at once.");
    } = 1;

    /// <summary>
    /// Gets the command lines that start the model servers on this machine, such as <c>ollama serve</c>, by the address of each (<see cref="LocalSetup.Server" />, or <see cref="LocalSetup.DefaultServer" />), none by default. Where nothing listens at the address when a model is to be listed or run, the command is run, and the server waited for. The prompter ends with itself the servers it started, and no others, and so does the end of this program.
    /// </summary>
    public IReadOnlyDictionary<Uri, string> LocalServerCommands { get; init; } = FrozenDictionary<Uri, string>.Empty;

    /// <summary>
    /// Gets how many prompts run at once on the servers that differ from <see cref="LocalPrompts" />, by the address of each, none by default. A server is told apart by its host and port, and where several addresses share them the smallest number counts.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A number is not positive.</exception>
    public IReadOnlyDictionary<Uri, int> LocalServerPrompts
    {
        get;
        init => field = value.Values.All(prompts => prompts > 0) ? value : throw new ArgumentOutOfRangeException(nameof(value), "At least one prompt has to run at once.");
    } = FrozenDictionary<Uri, int>.Empty;

    /// <summary>
    /// Gets how long a server started by <see cref="LocalServerCommands" /> may take until it answers, five minutes by default, in which some load their model.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">It is not positive, or longer than a timer takes.</exception>
    public TimeSpan LocalServerStartLimit
    {
        get;
        init => field = value > TimeSpan.Zero && value.TotalMilliseconds < uint.MaxValue - 1 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "The time has to be positive, and no longer than a timer takes.");
    } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets the environment variables that the tools' processes have besides those of this program, or without which they run where the value is <see langword="null" />. The MCP servers a tool starts have them too, as do the servers of <see cref="LocalServerCommands" />. What the library gives a tool stays as it is, so keys and addresses belong in the setup or above, and the folder a tool keeps its state in cannot be moved this way.
    /// </summary>
    public IReadOnlyDictionary<string, string?> ToolVariables { get; init; } = FrozenDictionary<string, string?>.Empty;

    /// <summary>
    /// Gets the environment variables that the commands of the AI (the shell tool, background tasks and the <see cref="FileToolCommand" />) have besides those of this program, or without which they run where the value is <see langword="null" />, such as the keys of the application. The commands have all others. A starter of the application's is given these to set (<see cref="PromptToolCommand.Variables" />).
    /// </summary>
    public IReadOnlyDictionary<string, string?> CommandVariables { get; init; } = FrozenDictionary<string, string?>.Empty;

    /// <summary>
    /// Gets the service that makes the images the AI asks for and how it is reached (an <see cref="OpenAiImageSetup" />, a <see cref="LocalImageSetup" /> or a <see cref="CustomImageSetup" /> with a generator of the application's own, with its API key if it has one), or <see langword="null" /> for none, which is the default, used by every session that has none of its own (<see cref="IPromptSessionTransientConfiguration.ImageGeneration" />). Only the sessions that allow it (<see cref="IPromptSessionConfiguration.IsImageGenerationAllowed" />) are offered the <c>generate_image</c> tool. The key lives in the environment and is not stored with the sessions. A setup that is not valid (an empty API key, say) only fails the sessions that allow image generation.
    /// </summary>
    public PromptImageSetup? ImageGeneration { get; init; }

    /// <summary>
    /// Gets the starter of the processes of the shell tool and of background tasks, or <see langword="null" /> to run them on this machine in the workspace folder, which is the default.
    /// </summary>
    public IToolProcessStarter? ToolProcesses { get; init; }

    /// <summary>
    /// Gets the command line that starts the program of the package <c>Markwardt.LiveAi.Files</c> where <see cref="ToolProcesses" /> runs commands, such as <c>dotnet /opt/liveai/Markwardt.LiveAi.Files.dll</c>, or <see langword="null" /> for none, which is the default. With it, finding, searching, listing everything below a folder, copying and deleting folders within a workspace, and within a temporary folder the application chose (<see cref="PromptSessionOptions.TempFolder" />), are done there, so that only what the AI gets to see comes to this machine, for files that are mounts of files elsewhere. A mount that shows a link as what it leads to needs it, as a folder deleted without it takes what its links lead to with it. It has to have the same version as this library. It is started in the workspace folder, and when it does not work, these tools fail and say why.
    /// </summary>
    public string? FileToolCommand { get; init; }

    /// <summary>
    /// Describes the members for <see cref="object.ToString" />, with the API keys and the values of variables hidden, so they do not end up in a log or a failure message.
    /// </summary>
    /// <param name="builder">Receives the text.</param>
    /// <returns><see langword="true" />, since members were written.</returns>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("ClaudeCommand = ").Append(ClaudeCommand);
        builder.Append(", ClaudeConfigFolder = ").Append(ClaudeConfigFolder);
        builder.Append(", ClaudeApiKey = ").Append(ClaudeApiKey is null ? string.Empty : "***");
        builder.Append(", ClaudeBaseUrl = ").Append(ClaudeBaseUrl);
        builder.Append(", CodexCommand = ").Append(CodexCommand);
        builder.Append(", CodexConfigFolder = ").Append(CodexConfigFolder);
        builder.Append(", CodexApiKey = ").Append(CodexApiKey is null ? string.Empty : "***");
        builder.Append(", CodexBaseUrl = ").Append(CodexBaseUrl);
        builder.Append(", CopilotCommand = ").Append(CopilotCommand);
        builder.Append(", CopilotConfigFolder = ").Append(CopilotConfigFolder);
        builder.Append(", CopilotApiKey = ").Append(CopilotApiKey is null ? string.Empty : "***");
        builder.Append(", LocalCommand = ").Append(LocalCommand);
        builder.Append(", LocalPrompts = ").Append(LocalPrompts);
        builder.Append(", LocalServerCommands = ").Append(string.Join(", ", LocalServerCommands.Keys));
        builder.Append(", LocalServerPrompts = ").Append(string.Join(", ", LocalServerPrompts.Select(server => $"{server.Key}: {server.Value}")));
        builder.Append(", LocalServerStartLimit = ").Append(LocalServerStartLimit);
        builder.Append(", ToolVariables = ").Append(string.Join(", ", ToolVariables.Keys));
        builder.Append(", CommandVariables = ").Append(string.Join(", ", CommandVariables.Keys));
        builder.Append(", ImageGeneration = ").Append(ImageGeneration);
        builder.Append(", ToolProcesses = ").Append(ToolProcesses);
        builder.Append(", FileToolCommand = ").Append(FileToolCommand);
        return true;
    }
}
