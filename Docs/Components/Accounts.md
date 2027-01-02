# Accounts

What the library does with the sign-ins of the tools. It never handles a token itself: each tool signs in, stores and renews its own, in a folder the library points it at (`CLAUDE_CONFIG_DIR`, `CODEX_HOME`, `COPILOT_HOME`).

## Signing in

An `IProviderAccount` per provider talks to the tool over an `IToolDialog`, a process that is asked one thing after another. It gives an `ISignInFlow`, and `PromptSignIn` adds what is the same everywhere: the states, the expiry, cancelling and reading who signed in.

- **Claude Code** is asked with control requests (`claude_authenticate`, `claude_oauth_wait_for_completion`, `claude_oauth_callback`) and not with `claude auth login`, which opens a browser on the machine. The page gives `code#state`. Claude Code names no time limit, so the library sets one of 15 minutes.
- **Codex** uses the device code of its app server (`account/login/start`), with the same limit. A named account is told to keep its credentials in a file, since sessions run in a folder of the library's that links to it.
- **GitHub Copilot** uses its device code (`account.authenticate.*`), whose limit it gives. It saves an account without choosing it, so the library sets `lastLoggedInUser` once the tool has ended.

Copilot normally stores tokens in the system's keychain, which all its folders share. An account other than the machine's therefore has `storeTokenPlaintext` set: its token is in its folder, in a file only the user can read, and signing out removes it there without touching the keychain. Copilot also falls back on the account of the GitHub CLI when it has none. For a named account a program that fails stands in for `gh` (on Windows the folder of `gh.exe` is left out of the `PATH`), so that a session never runs on another account than the one named.

## Whose sign-in

A setup without an account, or with one of the folders the machine's sign-in can be in (that of the environment, of the tool's variable and the usual one, with links followed), is for the machine's own sign-in, which only changes with `allowMachine`. A sign-in marks an empty folder it makes with `.liveai-account`, and `Forget` deletes nothing without that mark. `Adopt` puts the mark on a folder of the application's choosing, only when the tool says that it holds a sign-in, so that a mistaken path is not taken over (a Copilot folder without its file is not even looked into, as reading it makes things there). `Adopt` and `Forget` refuse the machine's folders, the home folder and any folder that holds one of them, with links followed at every step of the path. No other call makes the folder, since the tools would leave files in it.

## Connectors

Nothing of an account reaches a session by default. With connectors named, the engine's `Prepare` asks the tool what the account has, keeps the answer for ten minutes and fails for one that is missing.

- **Claude Code** loads connectors only without `--strict-mcp-config`. It is then started with an `allowedMcpServers` list of exactly the connectors' addresses and the session's own servers, and a `deniedMcpServers` list of every other server it reported, since lists in the user's settings add to the first. Listing takes a few seconds, as connectors turn up some time after the start.
- **Codex** gets its `apps` feature back with every app off but the named ones, whose calls are approved in advance, since nobody is there to approve them.
- **GitHub Copilot** has connectors, but reports them as disabled when it is driven by a program, whatever feature flags it is given, and could only take all of them.

## Finding and installing

`ToolFinder` looks at the command of the environment first and then in the folders the makers' installers and the usual package managers use. `ToolInstaller` runs the script its maker publishes, downloaded over HTTPS into a folder only the user can read, or a package manager where there is no script (Copilot and OpenCode on Windows). It has no terminal an installer could ask on, so those that can are told not to.
