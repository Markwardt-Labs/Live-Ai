namespace Markwardt.LiveAi.Tests.Integration;

[Collection("Processes")]
public sealed class AccountTests : IDisposable
{
    private readonly TempFolder temp = new();

    private readonly TimeSpan patience = TimeSpan.FromSeconds(60);

    private readonly Prompter prompter;

    public AccountTests()
    {
        prompter = new Prompter(temp.Combine("data"), environment: new PromptEnvironment
        {
            ClaudeCommand = Claude(),
            CodexCommand = Codex(),
            CopilotCommand = temp.Script("copilot", $"""
                case "$*" in *--version*) echo 1.0.129; exit 0 ;; esac
                command -v gh > "$PWD/gh.txt"
                exec dotnet '{typeof(HostProgram).Assembly.Location}' copilot-stand-in "$PWD"
                """),
            ClaudeConfigFolder = temp.Combine("machine"),
            CodexConfigFolder = temp.Combine("machine"),
            CopilotConfigFolder = temp.Combine("machine")
        });
        Directory.CreateDirectory(temp.Combine("machine"));
    }

    public void Dispose()
        => temp.Dispose();

    // Signed in when the folder has the file "who". The code that is right is "right#here".
    private string Claude()
        => temp.Script("claude", """
            case " $* " in
            *" --version "*) echo "2.1.358 (Claude Code)"; exit 0;;
            *" auth status "*)
              if [ -f "$CLAUDE_CONFIG_DIR/who" ]; then printf '{\n  "loggedIn": true,\n  "email": "%s",\n  "subscriptionType": "max"\n}\n' "$(cat "$CLAUDE_CONFIG_DIR/who")"; exit 0; fi
              echo '{"loggedIn": false}'; exit 1;;
            *" auth logout "*) rm -f "$CLAUDE_CONFIG_DIR/who"; exit 0;;
            esac
            printf '%s\n' "$@" > "$PWD/args.txt"
            wait=
            while IFS= read -r line; do
              id=$(printf '%s' "$line" | sed -n 's/.*"request_id":"\([^"]*\)".*/\1/p')
              ok() { echo "{\"type\":\"control_response\",\"response\":{\"subtype\":\"success\",\"request_id\":\"$1\",\"response\":$2}}"; }
              case "$line" in
              *claude_authenticate*) ok "$id" '{"manualUrl":"https://claude.test/authorize?code=true&state=here","automaticUrl":"https://claude.test/other"}';;
              *claude_oauth_wait*) wait=$id;;
              *claude_oauth_callback*)
                case "$line" in
                *'"authorizationCode":"right","state":"here"'*) echo someone@test > "$CLAUDE_CONFIG_DIR/who"; ok "$wait" '{"account":{}}';;
                *) echo "{\"type\":\"control_response\",\"response\":{\"subtype\":\"error\",\"request_id\":\"$wait\",\"error\":\"That code was not accepted.\"}}";;
                esac;;
              *mcp_status*) ok "$id" "$(cat "$PWD/servers.json")";;
              *) ok "$id" '{}';;
              esac
            done
            """, false);

    private string Codex()
        => temp.Script("codex", """
            case " $* " in *" --version "*) echo "codex-cli 0.180.0"; exit 0;; esac
            printf '%s\n' "$@" > "$PWD/args.txt"
            while IFS= read -r line; do
              id=$(printf '%s' "$line" | sed -n 's/^{"id":\([0-9][0-9]*\),.*/\1/p')
              case "$line" in
              *'"account/read"'*)
                if [ -f "$CODEX_HOME/auth.json" ]; then echo "{\"id\":$id,\"result\":{\"account\":{\"type\":\"chatgpt\",\"email\":\"someone@test\",\"planType\":\"plus\"}}}"; else echo "{\"id\":$id,\"result\":{\"account\":null}}"; fi;;
              *'"account/login/start"'*)
                echo "{\"id\":$id,\"result\":{\"type\":\"chatgptDeviceCode\",\"loginId\":\"login\",\"verificationUrl\":\"https://codex.test/device\",\"userCode\":\"WXYZ-9\"}}"
                ( while [ ! -f "$PWD/approved" ] && [ ! -f "$PWD/refused" ] && [ ! -f "$PWD/canceled" ]; do sleep 0.02; done
                  if [ -f "$PWD/approved" ]; then echo '{}' > "$CODEX_HOME/auth.json"; echo '{"method":"account/login/completed","params":{"loginId":"login","success":true,"error":null}}'
                  else echo '{"method":"account/login/completed","params":{"loginId":"login","success":false,"error":"access denied"}}'; fi ) &;;
              *'"account/login/cancel"'*) : > "$PWD/canceled"; echo "{\"id\":$id,\"result\":{\"status\":\"canceled\"}}";;
              *'"account/logout"'*) rm -f "$CODEX_HOME/auth.json"; echo "{\"id\":$id,\"result\":{}}";;
              *'"app/installed"'*) echo "{\"id\":$id,\"result\":$(cat "$PWD/apps.json")}";;
              *) if [ -n "$id" ]; then echo "{\"id\":$id,\"result\":{}}"; fi;;
              esac
            done
            """);

    private PromptSetup Setup(PromptProvider provider, string? account = "account")
    {
        string? folder = account is null ? null : temp.Combine(account);
        return provider switch
        {
            PromptProvider.Claude => new ClaudeSetup { Account = folder },
            PromptProvider.Codex => new CodexSetup { Account = folder },
            _ => new CopilotSetup { Account = folder }
        };
    }

    private async Task<PromptAccount> SignIn(PromptSetup setup, bool allowMachine = false)
    {
        await using IPromptSignIn signIn = await prompter.Accounts.SignIn(setup, allowMachine);

        if (signIn.NeedsCode)
        {
            await signIn.Enter("right#here");
        }
        else
        {
            File.WriteAllText(temp.Combine("approved"), string.Empty);
        }

        return await signIn.Completion.WaitAsync(patience);
    }

    [Theory]
    [InlineData(PromptProvider.Claude, "https://claude.test/authorize?code=true&state=here", null, "someone@test", "max")]
    [InlineData(PromptProvider.Codex, "https://codex.test/device", "WXYZ-9", "someone@test", "plus")]
    [InlineData(PromptProvider.Copilot, "https://github.com/login/device", "ABCD-1234", "someone", "individual")]
    public async Task AnAccount_IsSignedInToAndOutOfAndForgottenWithoutTouchingTheMachine(PromptProvider provider, string address, string? code, string name, string plan)
    {
        PromptSetup setup = Setup(provider);
        List<PromptSignInState> states = [];
        Assert.Null(await prompter.Accounts.Get(setup));
        Assert.Empty(await prompter.Accounts.ListConnectors(setup));
        Assert.False((await prompter.GetStatus(setup)).IsSignedIn);
        Assert.Equal("missing_account", (await Assert.ThrowsAsync<PromptException>(() => prompter.Create(setup))).Failure.Code);
        Assert.Equal("missing_account", (await Assert.ThrowsAsync<PromptException>(() => prompter.ListModels(setup))).Failure.Code);
        Assert.Equal("missing_account", (await prompter.Test(setup)).Failure?.Code);
        Assert.False(Directory.Exists(temp.Combine("account")));

        await using (IPromptSignIn signIn = await prompter.Accounts.SignIn(setup, false, new Direct<PromptSignInState>(states.Add)))
        {
            Assert.Equal(new Uri(address), signIn.Address);
            Assert.Equal(code, signIn.Code);
            Assert.Equal(code is null, signIn.NeedsCode);
            Assert.Equal(PromptSignInState.Waiting, signIn.State);

            if (signIn.NeedsCode)
            {
                await signIn.Enter(" right#here ");
            }
            else
            {
                File.WriteAllText(temp.Combine("approved"), string.Empty);
            }

            Assert.Equal(new PromptAccount { Name = name, Plan = plan }, await signIn.Completion.WaitAsync(patience));
        }

        Assert.Equal(code is null ? [PromptSignInState.Waiting, PromptSignInState.Checking, PromptSignInState.Completed] : [PromptSignInState.Waiting, PromptSignInState.Completed], states);
        Assert.Null(await prompter.Accounts.Get(Setup(provider, "other")));
        PromptToolStatus status = await prompter.GetStatus(setup);
        Assert.True(status is { IsInstalled: true, IsSignedIn: true, Failure: null });
        Assert.Equal(name, status.Account?.Name);
        Assert.NotNull(status.Version);

        await prompter.Accounts.SignOut(setup);
        Assert.Null(await prompter.Accounts.Get(setup));
        Assert.False((await prompter.GetStatus(setup)).IsSignedIn);

        Assert.True(await prompter.Accounts.Forget(setup));
        Assert.False(Directory.Exists(temp.Combine("account")));
        Assert.False(await prompter.Accounts.Forget(setup));
        Assert.DoesNotContain(Directory.EnumerateFiles(temp.Combine("machine")), file => Path.GetFileName(file) is "who" or "auth.json" or "config.json");
    }

    [Theory]
    [InlineData(PromptProvider.Claude)]
    [InlineData(PromptProvider.Codex)]
    [InlineData(PromptProvider.Copilot)]
    public async Task TheMachinesOwnSignIn_IsOnlyChangedWhenTheCallerSaysSo(PromptProvider provider)
    {
        foreach (PromptSetup setup in (PromptSetup[])[Setup(provider, null), Setup(provider, "machine"), Setup(provider, "machine/")])
        {
            await Assert.ThrowsAsync<ArgumentException>(() => prompter.Accounts.SignIn(setup));
            await Assert.ThrowsAsync<ArgumentException>(() => prompter.Accounts.SignOut(setup));
            await Assert.ThrowsAsync<ArgumentException>(() => prompter.Accounts.Forget(setup));
        }

        Assert.NotNull((await SignIn(Setup(provider, null), true)).Name);
        await prompter.Accounts.SignOut(Setup(provider, null), true);
        Assert.Null(await prompter.Accounts.Get(Setup(provider, null)));
    }

    [Fact]
    public async Task AWrongCode_FailsTheSignIn()
    {
        await using IPromptSignIn signIn = await prompter.Accounts.SignIn(Setup(PromptProvider.Claude));
        await signIn.Enter("wrong");

        PromptException exception = await Assert.ThrowsAsync<PromptException>(() => signIn.Completion.WaitAsync(patience));

        Assert.Equal((PromptFailureKind.Authentication, "sign_in_failed", "That code was not accepted."), (exception.Failure.Kind, exception.Failure.Code, exception.Failure.Message));
        Assert.Equal(PromptSignInState.Failed, signIn.State);
        await PromptAssert.Fails(PromptFailureKind.WrongState, () => signIn.Enter("again"));
    }

    [Fact]
    public async Task ARefusedCode_FailsTheSignIn()
    {
        await using IPromptSignIn signIn = await prompter.Accounts.SignIn(Setup(PromptProvider.Codex));
        File.WriteAllText(temp.Combine("refused"), string.Empty);

        Assert.Equal("access denied", (await Assert.ThrowsAsync<PromptException>(() => signIn.Completion.WaitAsync(patience))).Message);
    }

    [Theory]
    [InlineData(PromptProvider.Claude)]
    [InlineData(PromptProvider.Codex)]
    [InlineData(PromptProvider.Copilot)]
    public async Task ACanceledSignIn_TellsTheToolAndLeavesTheAccountSignedOut(PromptProvider provider)
    {
        IPromptSignIn signIn = await prompter.Accounts.SignIn(Setup(provider));

        await signIn.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => signIn.Completion);
        Assert.Equal(PromptSignInState.Canceled, signIn.State);
        Assert.Equal(provider != PromptProvider.Claude, File.Exists(temp.Combine("canceled")));
        Assert.Null(await prompter.Accounts.Get(Setup(provider)));
        await signIn.DisposeAsync();
    }

    [Fact]
    public async Task Adopt_LetsAFolderThatHoldsASignInBeForgotten()
    {
        PromptSetup setup = Setup(PromptProvider.Codex);
        Directory.CreateDirectory(temp.Combine("account"));
        File.WriteAllText(temp.Combine("account/mine.txt"), "mine");

        await PromptAssert.Fails(PromptFailureKind.Authentication, () => prompter.Accounts.Adopt(setup));
        await SignIn(setup);
        await prompter.Accounts.Adopt(setup);

        Assert.True(await prompter.Accounts.Forget(setup));
        Assert.False(Directory.Exists(temp.Combine("account")));
        await Assert.ThrowsAsync<ArgumentException>(() => prompter.Accounts.Adopt(Setup(PromptProvider.Codex, null)));
    }

    [Theory]
    [InlineData("alias/machine")]
    [InlineData("alias/machine/")]
    [InlineData("")]
    public async Task AdoptAndForget_NeverTakeTheMachinesFolderOrOneThatHoldsIt(string account)
    {
        await SignIn(Setup(PromptProvider.Codex, null), true);
        Directory.CreateSymbolicLink(temp.Combine("alias"), temp.Path);
        PromptSetup setup = Setup(PromptProvider.Codex, account);

        await Assert.ThrowsAsync<ArgumentException>(() => prompter.Accounts.Adopt(setup));
        await Assert.ThrowsAsync<ArgumentException>(() => prompter.Accounts.Forget(setup));

        Assert.True(Directory.Exists(temp.Combine("machine")));
        Assert.Empty(Directory.EnumerateFiles(temp.Path, ".liveai-account", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Adopt_OfACopilotFolderWithoutASignIn_ChangesNothingInIt()
    {
        Directory.CreateDirectory(temp.Combine("account"));

        await PromptAssert.Fails(PromptFailureKind.Authentication, () => prompter.Accounts.Adopt(Setup(PromptProvider.Copilot)));

        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Combine("account")));
    }

    [Fact]
    public async Task Forget_LeavesAFolderTheLibraryDidNotMake()
    {
        Directory.CreateDirectory(temp.Combine("account"));
        File.WriteAllText(temp.Combine("account/mine.txt"), "mine");
        await SignIn(Setup(PromptProvider.Codex));

        await Assert.ThrowsAsync<PromptException>(() => prompter.Accounts.Forget(Setup(PromptProvider.Codex)));

        Assert.True(File.Exists(temp.Combine("account/mine.txt")));
        Assert.True(File.Exists(temp.Combine("account/auth.json")));
    }

    [Fact]
    public async Task ACopilotAccount_KeepsItsTokensInItsFolderAndNeverAsksTheGitHubCli()
    {
        temp.Script("gh", "exit 0");
        string? before = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", $"{temp.Path}{Path.PathSeparator}{before}");

        try
        {
            await prompter.Accounts.Get(Setup(PromptProvider.Copilot, null));
            Assert.Equal(temp.Combine("gh"), File.ReadAllText(temp.Combine("gh.txt")).Trim());
            await SignIn(Setup(PromptProvider.Copilot));
            Assert.NotEqual(temp.Combine("gh"), File.ReadAllText(temp.Combine("gh.txt")).Trim());
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", before);
        }

        string sessions = Path.Combine(temp.Combine("account"), "liveai");
        Assert.Contains("secret", File.ReadAllText(Path.Combine(sessions, "config.json")), StringComparison.Ordinal);
        Assert.Equal("{\"storeTokenPlaintext\":true}", File.ReadAllText(Path.Combine(sessions, "settings.json")));
        await prompter.Accounts.SignOut(Setup(PromptProvider.Copilot));
        Assert.DoesNotContain("secret", File.ReadAllText(Path.Combine(sessions, "config.json")), StringComparison.Ordinal);
        Assert.Equal("{\"trusted\":true}", File.ReadAllText(temp.Combine("account/config.json")));
    }

    [Fact]
    public async Task ASession_MovesBetweenAccounts()
    {
        Directory.CreateDirectory(temp.Combine("account"));
        await using IPromptSession session = await prompter.Create(Setup(PromptProvider.Claude));

        Assert.Equal("missing_account", (await Assert.ThrowsAsync<PromptException>(() => session.Switch(Setup(PromptProvider.Codex, "other")))).Failure.Code);
        await session.Switch(Setup(PromptProvider.Claude) is ClaudeSetup same ? same with { Models = PromptCapabilityModels.All("fable") } : throw new InvalidOperationException());
        await session.Switch(Setup(PromptProvider.Codex));
        await session.Switch(new ClaudeSetup());

        string stored = Assert.Single(Directory.EnumerateFiles(temp.Combine("data"), $"*{session.Id}*.json", SearchOption.AllDirectories).Concat(Directory.EnumerateFiles(temp.Combine("data"), "*.json", SearchOption.AllDirectories)).Distinct());
        Assert.Contains("Claude", session.Provider.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("\"Account\":", await File.ReadAllTextAsync(stored), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingTool_IsSaidAsSuch()
    {
        prompter.Reconfigure(prompter.Environment with { ClaudeCommand = temp.Combine("missing") });

        Assert.Equal(PromptFailureKind.ToolMissing, (await Assert.ThrowsAnyAsync<PromptException>(() => prompter.Accounts.Get(new ClaudeSetup()))).Failure.Kind);
        PromptToolStatus status = await prompter.GetStatus(new ClaudeSetup());
        Assert.Equal((false, null, PromptFailureKind.ToolMissing), (status.IsInstalled, status.IsSignedIn, status.Failure?.Kind));
    }

    [Fact]
    public async Task AStatusWithAKey_IsSignedInWithoutAnAccount()
    {
        PromptToolStatus status = await prompter.GetStatus(new ClaudeSetup { ApiKey = "key" });

        Assert.True(status.IsSignedIn);
        Assert.Null(status.Account);
        Assert.Empty(await prompter.GetWindows(new ClaudeSetup { ApiKey = "key" }));
    }

    [Fact]
    public async Task LocalModels_HaveNoAccount()
    {
        LocalSetup setup = new() { Models = PromptCapabilityModels.All("m") };

        await PromptAssert.Fails(PromptFailureKind.Unsupported, () => prompter.Accounts.Get(setup));
        Assert.Empty(await prompter.GetWindows(setup));
    }

    [Fact]
    public async Task LocalModels_NeedNoModelToBeAskedAbout()
    {
        prompter.Reconfigure(prompter.Environment with { LocalCommand = temp.Combine("missing") });

        Assert.False((await prompter.GetStatus(new LocalSetup())).IsInstalled);
        Assert.Empty(await prompter.GetWindows(new LocalSetup()));
    }

    [Fact]
    public async Task Connectors_AreListedWithWhetherTheyCanBeUsed()
    {
        File.WriteAllText(temp.Combine("servers.json"), """{"mcpServers":[{"name":"claude.ai My Mail","status":"connected","scope":"claudeai","config":{"type":"claudeai-proxy","id":"m1","url":"https://mail.test/mcp"}},{"name":"claude.ai Files","status":"needs-auth","scope":"claudeai","config":{"type":"claudeai-proxy","id":"f1","url":"https://files.test/mcp"}},{"name":"plugin:x","status":"connected","scope":"dynamic","config":{"type":"http","url":"https://x.test"}}]}""".ReplaceLineEndings(string.Empty));
        File.WriteAllText(temp.Combine("apps.json"), """{"apps":[{"id":"a1","runtimeName":"Mail","enabled":true,"callable":true},{"id":"a2","runtimeName":null,"enabled":true,"callable":false}]}""");

        Assert.Equal([new PromptConnector { Id = "m1", Name = "My Mail", IsUsable = true }, new PromptConnector { Id = "f1", Name = "Files", IsUsable = false }], await prompter.Accounts.ListConnectors(Setup(PromptProvider.Claude, null)));
        Assert.Equal([new PromptConnector { Id = "a1", Name = "Mail", IsUsable = true }, new PromptConnector { Id = "a2", Name = "a2", IsUsable = false }], await prompter.Accounts.ListConnectors(Setup(PromptProvider.Codex, null)));
        Assert.Empty(await prompter.Accounts.ListConnectors(Setup(PromptProvider.Copilot, null)));
    }

    [Fact]
    public async Task AClaudeSession_IsLetAtTheNamedConnectorsAndItsOwnServersOnly()
    {
        File.WriteAllText(temp.Combine("servers.json"), """{"mcpServers":[{"name":"claude.ai My Mail","status":"connected","scope":"claudeai","config":{"id":"m1","url":"https://mail.test/mcp"}},{"name":"claude.ai Files","status":"needs-auth","scope":"claudeai","config":{"id":"f1","url":"https://files.test/mcp"}},{"name":"plugin:x","status":"connected","scope":"dynamic","config":{"url":"https://x.test"}}]}""");
        ClaudeEngine engine = new(temp.Combine("claude"), temp.Combine("machine")) { Connectors = ["my mail"] };
        PromptEngineStart given = new() { WorkingFolder = temp.Path, Instructions = string.Empty, Servers = [new PromptEngineServer { Name = "liveai", Url = "http://127.0.0.1:1/mcp" }, new PromptEngineServer { Name = "own", Command = "/bin/own", Arguments = ["a", "b"] }] };

        await engine.Prepare(given);
        List<string> arguments = [.. engine.CreatePersistentStart(given).ArgumentList];

        Assert.DoesNotContain("--strict-mcp-config", arguments);
        Assert.Equal("""{"allowedMcpServers":[{"serverUrl":"https://mail.test/mcp"},{"serverUrl":"http://127.0.0.1:1/mcp"},{"serverCommand":["/bin/own","a","b"]}],"deniedMcpServers":[{"serverName":"claude.ai Files"},{"serverName":"plugin:x"}]}""", arguments[arguments.IndexOf("--settings") + 1]);
        Assert.Equal("mcp__liveai,mcp__own,mcp__claude_ai_My_Mail", arguments[arguments.IndexOf("--allowedTools") + 1]);

        foreach (string missing in (string[])["Calendar", "Files"])
        {
            Assert.Equal("connector_missing", (await Assert.ThrowsAsync<PromptException>(() => new ClaudeEngine(temp.Combine("claude"), temp.Combine("machine")) { Connectors = [missing] }.Prepare(given))).Failure.Code);
        }
    }

    [Fact]
    public async Task ACodexSession_IsLetAtTheNamedConnectorsOnly()
    {
        File.WriteAllText(temp.Combine("apps.json"), """{"apps":[{"id":"a1","runtimeName":"Mail","enabled":true,"callable":true},{"id":"a2","runtimeName":"Files","enabled":true,"callable":true}]}""");
        PromptEngineStart given = new() { WorkingFolder = temp.Path, Instructions = string.Empty };
        CodexEngine engine = new(temp.Combine("codex"), temp.Combine("machine")) { Connectors = ["Mail"] };
        CodexEngine plain = new(temp.Combine("codex"), temp.Combine("machine"));

        await engine.Prepare(given);
        await plain.Prepare(given);

        Collection<string> arguments = engine.CreatePersistentStart(given).ArgumentList;
        Assert.Contains("features.apps=true", arguments);
        Assert.DoesNotContain("features.apps=false", arguments);
        Assert.Contains("features.plugins=false", arguments);
        Assert.Contains("apps={\"_default\"={enabled=false},\"a1\"={enabled=true,default_tools_approval_mode=\"approve\"}}", arguments);
        Assert.Contains("features.apps=false", plain.CreatePersistentStart(given).ArgumentList);
    }

    private sealed class Direct<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value)
            => report(value);
    }
}
