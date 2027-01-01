namespace Markwardt.LiveAi;

/// <summary>
/// An external MCP server whose tools the AI can use: a program the tool starts (<see cref="Stdio" />) or one that is reached over HTTP (<see cref="Http" />). What it holds is given to the tool on its input, in its environment or in a file that only this user can read, never on a command line, and is not stored with the session.
/// </summary>
public sealed record PromptMcpServer
{
    /// <summary>
    /// Describes a server that is a program talking over its standard input and output.
    /// </summary>
    /// <param name="command">The program.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <returns>The server.</returns>
    public static PromptMcpServer Stdio(string command, params string[] arguments)
        => new() { Command = command, Arguments = arguments };

    /// <summary>
    /// Describes a server that is reached over HTTP.
    /// </summary>
    /// <param name="url">The address.</param>
    /// <param name="bearerTokenVariable">The name of the environment variable that holds the bearer token, or <see langword="null" /> for none.</param>
    /// <returns>The server.</returns>
    public static PromptMcpServer Http(string url, string? bearerTokenVariable = null)
        => new() { Url = url, BearerTokenVariable = bearerTokenVariable };

    /// <summary>
    /// Gets the program to start for a server that talks over its standard input and output, or <see langword="null" /> for an HTTP server.
    /// </summary>
    public string? Command { get; init; }

    /// <summary>
    /// Gets the arguments of <see cref="Command" />.
    /// </summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>
    /// Gets environment variables set for <see cref="Command" />, besides the ones the tool passes on.
    /// </summary>
    public IReadOnlyDictionary<string, string> EnvironmentVariables { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Gets the address of an HTTP server, or <see langword="null" /> for a program the tool starts.
    /// </summary>
    public string? Url { get; init; }

    /// <summary>
    /// Gets the name of an environment variable that holds the bearer token the HTTP server wants, or <see langword="null" /> for none.
    /// </summary>
    public string? BearerTokenVariable { get; init; }

    /// <summary>
    /// Gets the headers sent to an HTTP server with every request, such as the key it wants. A name is made of the characters HTTP allows and a value of printable ASCII without the likes of <c>$NAME</c>, <c>${NAME}</c>, <c>{env:NAME}</c> and <c>{file:path}</c>, which the tools would fill in, and <c>Authorization</c> is not given together with <see cref="BearerTokenVariable" />.
    /// </summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();

    /// <inheritdoc />
    public bool Equals(PromptMcpServer? other)
        => other is not null && Command == other.Command && Url == other.Url && BearerTokenVariable == other.BearerTokenVariable && Arguments.SequenceEqual(other.Arguments) && Same(EnvironmentVariables, other.EnvironmentVariables) && Same(Headers, other.Headers);

    /// <inheritdoc />
    public override int GetHashCode()
        => HashCode.Combine(Command, Url, BearerTokenVariable, Arguments.Count);

    private bool Same(IReadOnlyDictionary<string, string> first, IReadOnlyDictionary<string, string> second)
        => first.Count == second.Count && first.All(entry => second.TryGetValue(entry.Key, out string? value) && value == entry.Value);

    /// <summary>
    /// Describes the members for <see cref="object.ToString" /> without the values of the headers and variables, which can be secret.
    /// </summary>
    /// <param name="builder">Receives the text.</param>
    /// <returns><see langword="true" />, since members were written.</returns>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Command = ").Append(Command);
        builder.Append(", Arguments = ").Append(Arguments.Count);
        builder.Append(", EnvironmentVariables = ").Append(string.Join(", ", EnvironmentVariables.Keys));
        builder.Append(", Url = ").Append(Url);
        builder.Append(", BearerTokenVariable = ").Append(BearerTokenVariable);
        builder.Append(", Headers = ").Append(string.Join(", ", Headers.Keys));
        return true;
    }
}
