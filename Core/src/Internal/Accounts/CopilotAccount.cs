namespace Markwardt.LiveAi;

/// <summary>
/// An account of GitHub Copilot, which is signed in to with a code that is entered at an address. Copilot keeps its tokens in the system's keychain, which all folders share, so an account other than the machine's own has them in its folder, readable by the user only.
/// </summary>
/// <param name="command">The command that starts Copilot.</param>
/// <param name="folder">The folder of the account, or <see langword="null" /> for the tool's usual one.</param>
/// <param name="isNamed">Whether the account is another than the machine's own.</param>
/// <param name="variables">The variables of the application that the tool is not given.</param>
internal sealed class CopilotAccount(string command, string? folder, bool isNamed, IToolVariables variables) : IProviderAccount
{
    private readonly ITurnRunner runner = new TurnRunner();

    private readonly ICopilotHome homes = new CopilotHome();

    private readonly ICopilotSignInFile files = new CopilotSignInFile();

    private readonly IConfinement confinement = new Confinement();

    private readonly string home = folder ?? Environment.GetEnvironmentVariable("COPILOT_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".copilot");

    /// <inheritdoc />
    public async Task<PromptAccount?> Read(CancellationToken cancellation = default)
    {
        await using IToolDialog dialog = Open(homes.Prepare(home));
        JsonElement account = await Current(dialog, cancellation);
        return account.ValueKind == JsonValueKind.Object ? new PromptAccount { Name = Text(account, "login"), Plan = Text(Member(account, "copilotUser"), "copilot_plan") } : null;
    }

    /// <inheritdoc />
    public async Task<ISignInFlow> SignIn(CancellationToken cancellation = default)
    {
        if (isNamed)
        {
            files.KeepTokens(home);
        }

        IToolDialog dialog = Open(home);

        try
        {
            string flow = Text(await dialog.Ask("GitHub Copilot", "account.authenticate.begin", new JsonObject { ["kind"] = "gitHub", ["method"] = "device-code" }, cancellation), "flowId") ?? throw new PromptException("GitHub Copilot did not start a sign-in.");
            JsonElement step = await dialog.Ask("GitHub Copilot", "account.authenticate.advance", new JsonObject { ["flowId"] = flow }, cancellation);

            if (Text(step, "kind") != "device-code" || !Uri.TryCreate(Text(step, "verificationUri"), UriKind.Absolute, out Uri? address))
            {
                throw new PromptException(Text(step, "message") ?? "GitHub Copilot gave no address to sign in at.");
            }

            return new SignInFlow(dialog)
            {
                Address = address,
                Code = Text(step, "userCode"),
                Lifetime = step.TryGetProperty("expiresIn", out JsonElement seconds) && seconds.TryGetInt32(out int left) && left > 0 ? TimeSpan.FromSeconds(left) : TimeSpan.FromMinutes(15),
                Ended = token => Ended(dialog, flow, token),
                GivenUp = token => dialog.Request("account.authenticate.cancel", new JsonObject { ["flowId"] = flow }, token)
            };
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
        if (isNamed)
        {
            files.Remove(home);
            files.Remove(homes.Folder(home));
            return;
        }

        await using IToolDialog dialog = Open(home);
        JsonElement account = await Current(dialog, cancellation);

        if (account.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (Text(account, "type") != "user")
        {
            throw new PromptException("GitHub Copilot runs on the sign-in of another program here, such as the GitHub CLI, which has to be signed out there.");
        }

        JsonElement saved = await dialog.Ask("GitHub Copilot", "account.list", [], cancellation);
        string id = saved.ValueKind == JsonValueKind.Array && saved.EnumerateArray().FirstOrDefault(entry => Text(entry, "login") == Text(account, "login") && Text(entry, "authSource") is null or "") is { ValueKind: JsonValueKind.Object } found && Text(found, "accountId") is { } known ? known : throw new PromptException("GitHub Copilot did not say which account to sign out.");
        await dialog.Ask("GitHub Copilot", "account.logout", new JsonObject { ["accountId"] = id }, cancellation);
    }

    private async Task Ended(IToolDialog dialog, string flow, CancellationToken cancellation = default)
    {
        bool consents = false;

        while (true)
        {
            JsonObject advance = new() { ["flowId"] = flow };

            // Asked for where there is no keychain. Keeping the tokens in the folder is what signing in here comes to then.
            if (consents)
            {
                advance["allowPlaintext"] = true;
            }

            JsonElement step = await dialog.Request("account.authenticate.advance", advance, cancellation);

            switch (Text(step, "kind"))
            {
                case "completed":
                    // It is saved and not chosen, and the tool writes the file too until it has ended.
                    await dialog.DisposeAsync();
                    files.Choose(home, Text(Member(step, "account"), "login"));
                    return;
                case "plaintext-consent-required" when !consents:
                    consents = true;
                    break;
                case "device-code":
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellation);
                    break;
                default:
                    throw new PromptException(Text(step, "message") ?? "GitHub Copilot could not sign in.");
            }
        }
    }

    private async Task<JsonElement> Current(IToolDialog dialog, CancellationToken cancellation = default)
        => Member(await dialog.Ask("GitHub Copilot", "account.getCurrentAuth", [], cancellation), "authInfo");

    private IToolDialog Open(string state)
    {
        ProcessStartInfo start = new(command, ["--headless", "--stdio", "--no-auto-update", "--log-level", "error", "--disable-builtin-mcps"]) { WorkingDirectory = Path.GetTempPath() };
        variables.Remove(start);
        start.Environment["COPILOT_AUTO_UPDATE"] = "false";
        start.Environment["COPILOT_HOME"] = state;

        if (isNamed)
        {
            confinement.BlockGitHub(start);
        }

        return new CopilotDialog(runner.Start("GitHub Copilot", start));
    }

    private JsonElement Member(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) ? value : default;

    private string? Text(JsonElement element, string name)
        => Member(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
}
