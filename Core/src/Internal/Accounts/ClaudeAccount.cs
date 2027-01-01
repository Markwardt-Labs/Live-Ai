namespace Markwardt.LiveAi;

/// <summary>
/// An account of Claude Code, which is signed in to with an address whose page gives a code to bring back.
/// </summary>
/// <param name="command">The command that starts Claude Code.</param>
/// <param name="folder">The folder of the account, or <see langword="null" /> for the tool's usual one.</param>
/// <param name="variables">The variables of the application that the tool is not given.</param>
internal sealed class ClaudeAccount(string command, string? folder, IToolVariables variables) : IProviderAccount
{
    private readonly ITurnRunner runner = new TurnRunner();

    private readonly TimeSpan patience = TimeSpan.FromSeconds(30);

    /// <inheritdoc />
    public async Task<PromptAccount?> Read(CancellationToken cancellation = default)
    {
        List<string> lines = [];

        try
        {
            await Run(["auth", "status"], lines, cancellation);
        }
        catch (PromptException exception) when (exception.Failure.Kind != PromptFailureKind.ToolMissing && lines.Count > 0)
        {
            // It also ends with a failure when nobody is signed in.
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(string.Join('\n', lines));
            JsonElement root = document.RootElement;
            return root.GetProperty("loggedIn").GetBoolean() ? new PromptAccount { Name = Text(root, "email"), Plan = Text(root, "subscriptionType") } : null;
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new PromptException("Claude Code did not say who is signed in.", exception);
        }
    }

    /// <inheritdoc />
    public async Task<ISignInFlow> SignIn(CancellationToken cancellation = default)
    {
        IToolDialog dialog = new ClaudeDialog(runner.Start("Claude Code", NewStart(["-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--strict-mcp-config", "--no-session-persistence", "--tools", string.Empty])));

        try
        {
            await dialog.Ask("Claude Code", "initialize", null, cancellation);
            JsonElement begun = await dialog.Ask("Claude Code", "claude_authenticate", new JsonObject { ["loginWithClaudeAi"] = true }, cancellation);

            if (!Uri.TryCreate(Text(begun, "manualUrl"), UriKind.Absolute, out Uri? address))
            {
                throw new PromptException("Claude Code gave no address to sign in at.");
            }

            string state = Regex.Match(address.Query, "[?&]state=([^&]*)", RegexOptions.CultureInvariant) is { Success: true } found ? Uri.UnescapeDataString(found.Groups[1].Value) : string.Empty;
            Task<JsonElement> ended = dialog.Request("claude_oauth_wait_for_completion", null, CancellationToken.None);
            _ = ended.ContinueWith(task => task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            return new SignInFlow(dialog) { Address = address, Ended = token => ended.WaitAsync(token), Taken = (code, token) => Hand(dialog, ended, code, state, token) };
        }
        catch
        {
            await dialog.DisposeAsync();
            throw;
        }
    }

    /// <inheritdoc />
    public Task SignOut(CancellationToken cancellation = default)
        => Run(["auth", "logout"], [], cancellation);

    /// <inheritdoc />
    public Task<IReadOnlyList<PromptConnector>> ListConnectors(CancellationToken cancellation = default)
        => new ClaudeConnectors(NewStart).List(cancellation);

    // The page gives the code and the state as one text. The tool does not answer what it is handed in every case, but the sign-in ends then.
    private async Task Hand(IToolDialog dialog, Task ended, string code, string state, CancellationToken cancellation = default)
    {
        string[] parts = code.Split('#', 2);
        Task<JsonElement> taken = dialog.Request("claude_oauth_callback", new JsonObject { ["authorizationCode"] = parts[0], ["state"] = parts.Length > 1 ? parts[1] : state }, CancellationToken.None);
        _ = taken.ContinueWith(task => task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        await Task.WhenAny(taken, ended).WaitAsync(cancellation);
    }

    private async Task Run(IReadOnlyList<string> arguments, List<string> lines, CancellationToken cancellation = default)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(patience);

        try
        {
            await foreach (string line in runner.Exchange("Claude Code", NewStart(arguments), [], true, limit.Token))
            {
                lines.Add(line);
            }
        }
        catch (OperationCanceledException exception) when (!cancellation.IsCancellationRequested)
        {
            throw new PromptException("Claude Code did not answer in time.", exception);
        }
    }

    private ProcessStartInfo NewStart(IReadOnlyList<string> arguments)
    {
        ProcessStartInfo start = new(command, arguments) { WorkingDirectory = Path.GetTempPath() };
        variables.Remove(start);

        if (folder is not null)
        {
            start.Environment["CLAUDE_CONFIG_DIR"] = folder;
        }

        return start;
    }

    private string? Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
