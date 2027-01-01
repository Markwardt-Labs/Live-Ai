namespace Markwardt.LiveAi;

/// <summary>
/// Where an engine's tool reaches the caller's tools: a local MCP server and the secret that opens it.
/// </summary>
internal sealed record ToolEndpoint
{
    /// <summary>
    /// Gets the name the tools are registered under in the tool, which prefixes their names there.
    /// </summary>
    public string ServerName => "liveai";

    /// <summary>
    /// Gets the name of the environment variable that carries <see cref="Token" /> to the tool.
    /// </summary>
    public string TokenVariable => "LIVEAI_TOOLS_TOKEN";

    /// <summary>
    /// Gets the address of the MCP server.
    /// </summary>
    public required string Url { get; init; }

    /// <summary>
    /// Gets the secret the tool presents to the server as a bearer token.
    /// </summary>
    public required string Token { get; init; }

    /// <summary>
    /// Gets the names of the tools the server offers.
    /// </summary>
    public required IReadOnlyList<string> Names { get; init; }

    /// <summary>
    /// Gets the first part of a path in the session storage (<c>.liveai-session</c>), which the AI is told about.
    /// </summary>
    public string SessionName { get; init; } = string.Empty;

    /// <summary>
    /// Gets the first part of a path in the temporary folder of the session (<c>.liveai-temp</c>), which the AI is told about.
    /// </summary>
    public string TempName { get; init; } = string.Empty;

    /// <summary>
    /// Gets the name of the tool that downloads files, or an empty text when the tools do not include it.
    /// </summary>
    public string DownloadName { get; init; } = string.Empty;

    /// <summary>
    /// Gets the most bytes a file in the session storage may have, which the AI is told about, or zero for no statement.
    /// </summary>
    public long FileLimit { get; init; }

    /// <summary>
    /// Gets how long what is unused in the temporary folder is kept, which the AI is told about, or zero for no statement.
    /// </summary>
    public TimeSpan Retention { get; init; }

    /// <summary>
    /// Gets a value indicating whether the tools include the shell tool, which decides what the AI is told about its access.
    /// </summary>
    public bool HasShell { get; init; }

    /// <summary>
    /// Gets a value indicating whether the workspace is only to be read, which the AI is told.
    /// </summary>
    public bool IsReadOnly { get; init; }

    /// <inheritdoc />
    public bool Equals(ToolEndpoint? other)
        => other is not null && Url == other.Url && Token == other.Token && HasShell == other.HasShell && IsReadOnly == other.IsReadOnly && TempName == other.TempName && FileLimit == other.FileLimit && Retention == other.Retention && Names.SequenceEqual(other.Names);

    /// <inheritdoc />
    public override int GetHashCode()
        => HashCode.Combine(Url, Token);
}

/// <summary>
/// What the AI is told about its tools.
/// </summary>
internal static class ToolEndpointExtensions
{
    private static string Paths(ToolEndpoint endpoint)
    {
        string limit = endpoint.FileLimit > 0 ? $", with files of up to {endpoint.FileLimit.DescribeSize()} each" : string.Empty;
        string expiry = endpoint.Retention > TimeSpan.Zero ? endpoint.Retention.DescribeDuration() : "a while";
        string download = endpoint.DownloadName.Length > 0 ? $" Save files from the web with {endpoint.DownloadName}, which puts them in {endpoint.TempName}/downloads unless you give a path." : string.Empty;

        string keeping = endpoint.IsReadOnly
            ? $"You can read the workspace but not change it, in any way: what you write goes to {endpoint.SessionName} or {endpoint.TempName}, and nowhere else."
            : "To keep something from them, copy it into the workspace with copy_file.";

        return $"A path you give the file tools is relative to your workspace, your working directory, which is kept for the long term, unless it starts with {endpoint.SessionName}, fast storage that lasts as long as this session{limit} (for example {endpoint.SessionName}/notes.txt), or {endpoint.TempName}, a temporary folder of this session outside the workspace, where what was not used for {expiry} is removed; list_directory with no path shows the workspace, {endpoint.SessionName} and {endpoint.TempName}. {keeping}{download}";
    }

    private static string Commands(ToolEndpoint endpoint)
        => $" The commands you run do not reach {endpoint.SessionName}, so copy a file out of it before a command uses it. They reach the temporary folder by the path in the environment variable LIVEAI_TEMP: write $LIVEAI_TEMP (%LIVEAI_TEMP% on Windows) in commands, for data that only commands need too, and {endpoint.TempName}/ in the file tools, which name the same folder. Never write {endpoint.TempName} in a command. Running a command counts as using everything in it, and the folder is removed when the session ends.";

    extension(ToolEndpoint? tools)
    {
        /// <summary>
        /// Gets the instructions that tell the AI how it can work, which keeps it from looking for files and programs it has no way to reach, followed by the instructions of the application and of the user.
        /// </summary>
        /// <param name="record">The session, whose external MCP servers and instructions are told about.</param>
        /// <returns>The text.</returns>
        public string Guidance(PromptSessionRecord record)
        {
            string external = record.McpServers.Count > 0 ? $" You may also use the tools of the MCP servers named {string.Join(", ", record.McpServers.Keys)}." : string.Empty;
            string access = tools switch
            {
                null when record.McpServers.Count == 0 => "You have no tools: you cannot read or change files or run programs, so answer from what you know.",
                null => $"You have no access to files of your own and cannot run programs.{external} Use only those tools.",
                { HasShell: true } => $"You have a shell tool and file tools, both in the MCP server named {tools.ServerName}, and no other way to reach this machine. The shell tool starts in your workspace. {Paths(tools)}{Commands(tools)}{external}",
                _ => $"You have no shell and no direct access to this machine. Your only way to work with files is the file tools of the MCP server named {tools.ServerName}. {Paths(tools)}{external}"
            };

            access = record.NativeSearch ? $"{access} You can also search the web with your own web search tool." : access;

            return record.AllInstructions is { } instructions ? $"{access}\n\n{instructions}" : access;
        }
    }

}
