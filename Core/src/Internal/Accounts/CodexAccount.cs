namespace Markwardt.LiveAi;

/// <summary>
/// An account of Codex, which is signed in to with a code that is entered at an address.
/// </summary>
/// <param name="command">The command that starts Codex.</param>
/// <param name="folder">The folder of the account, or <see langword="null" /> for the tool's usual one.</param>
/// <param name="isNamed">Whether the account is another than the machine's own.</param>
/// <param name="variables">The variables of the application that the tool is not given.</param>
internal sealed class CodexAccount(string command, string? folder, bool isNamed, IToolVariables variables) : IProviderAccount
{
    private readonly ITurnRunner runner = new TurnRunner();

    private readonly ICodexHome homes = new CodexHome();

    /// <inheritdoc />
    public async Task<PromptAccount?> Read(CancellationToken cancellation = default)
    {
        await using CodexDialog dialog = await Open(cancellation);
        JsonElement result = await dialog.Ask("Codex", "account/read", [], cancellation);

        return result.ValueKind == JsonValueKind.Object && result.TryGetProperty("account", out JsonElement account) && account.ValueKind == JsonValueKind.Object
            ? new PromptAccount { Name = Text(account, "email"), Plan = Text(account, "planType") }
            : null;
    }

    /// <inheritdoc />
    public async Task<ISignInFlow> SignIn(CancellationToken cancellation = default)
    {
        CodexDialog dialog = await Open(cancellation);

        try
        {
            JsonElement begun = await dialog.Ask("Codex", "account/login/start", new JsonObject { ["type"] = "chatgptDeviceCode" }, cancellation);

            if (Text(begun, "loginId") is not { } login || !Uri.TryCreate(Text(begun, "verificationUrl"), UriKind.Absolute, out Uri? address))
            {
                throw new PromptException("Codex gave no address to sign in at.");
            }

            return new SignInFlow(dialog) { Address = address, Code = Text(begun, "userCode"), Ended = token => Ended(dialog, login, token), GivenUp = token => dialog.Request("account/login/cancel", new JsonObject { ["loginId"] = login }, token) };
        }
        catch
        {
            await dialog.DisposeAsync();
            throw;
        }
    }

    /// <inheritdoc />
    public async Task SignOut(CancellationToken cancellation = default)
    {
        await using CodexDialog dialog = await Open(cancellation);
        await dialog.Ask("Codex", "account/logout", [], cancellation);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PromptConnector>> ListConnectors(CancellationToken cancellation = default)
        => new CodexConnectors(NewStart, () => homes.Prepare(folder ?? Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex"))).List(cancellation);

    private async Task Ended(CodexDialog dialog, string login, CancellationToken cancellation = default)
    {
        while (await dialog.Next(cancellation) is { } message)
        {
            if (Text(message, "method") == "account/login/completed" && message.TryGetProperty("params", out JsonElement ended) && (Text(ended, "loginId") ?? login) == login)
            {
                if (ended.TryGetProperty("success", out JsonElement success) && success.ValueKind == JsonValueKind.True)
                {
                    return;
                }

                throw new PromptException(Text(ended, "error") ?? "Codex could not sign in.");
            }
        }

        throw new PromptException("Codex stopped before it was signed in.");
    }

    private async Task<CodexDialog> Open(CancellationToken cancellation = default)
    {
        // Sessions are given the sign-in as a file, which the user's own settings may have moved to the keychain.
        CodexDialog dialog = new(runner.Start("Codex", NewStart(["app-server", .. isNamed ? (string[])["-c", "cli_auth_credentials_store=\"file\""] : []])));

        try
        {
            await dialog.Begin(cancellation);
            return dialog;
        }
        catch
        {
            await dialog.DisposeAsync();
            throw;
        }
    }

    private ProcessStartInfo NewStart(IReadOnlyList<string> arguments)
    {
        ProcessStartInfo start = new(command, arguments) { WorkingDirectory = Path.GetTempPath() };
        variables.Remove(start);

        if (folder is not null)
        {
            start.Environment["CODEX_HOME"] = folder;
        }

        return start;
    }

    private string? Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
