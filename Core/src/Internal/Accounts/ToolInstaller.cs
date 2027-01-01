namespace Markwardt.LiveAi;

/// <summary>
/// Installs the tools with the installers of their makers.
/// </summary>
internal interface IToolInstaller
{
    /// <summary>
    /// Runs the installer of a tool.
    /// </summary>
    /// <param name="provider">Whose tool.</param>
    /// <param name="progress">Told each line the installer writes, or <see langword="null" />.</param>
    /// <param name="cancellation">Ends the installer.</param>
    /// <returns>A task that completes once it has succeeded.</returns>
    /// <exception cref="PromptException">The installer could not be downloaded or failed.</exception>
    Task Install(PromptProvider provider, IProgress<string>? progress = null, CancellationToken cancellation = default);
}

/// <inheritdoc />
/// <param name="ways">Gets how each tool is installed, or <see langword="null" /> for the way of its maker.</param>
/// <param name="isWindows">Whether to install as on Windows, or <see langword="null" /> for the system this runs on.</param>
internal sealed class ToolInstaller(Func<PromptProvider, ToolInstall>? ways = null, bool? isWindows = null) : IToolInstaller
{
    private readonly ITurnRunner runner = new TurnRunner();

    private readonly bool windows = isWindows ?? OperatingSystem.IsWindows();

    private readonly TimeSpan patience = TimeSpan.FromMinutes(1);

    /// <inheritdoc />
    public async Task Install(PromptProvider provider, IProgress<string>? progress = null, CancellationToken cancellation = default)
    {
        ToolInstall way = Way(provider);
        using IPrivateFolder folder = new PrivateFolder();
        ProcessStartInfo start = new(way.Program) { WorkingDirectory = Path.GetTempPath() };
        IEnumerable<string> script = way.Script is { } address ? [folder.Write(windows ? "install.ps1" : "install.sh", await Download(address, cancellation))] : [];

        foreach (string argument in way.Before.Concat(script).Concat(way.After))
        {
            start.ArgumentList.Add(argument);
        }

        foreach ((string name, string value) in way.Variables)
        {
            start.Environment[name] = value;
        }

        await foreach (string line in runner.Exchange($"The installer of {provider}", start, [], true, cancellation))
        {
            progress?.Report(line);
        }
    }

    /// <summary>
    /// Gets how a tool is installed.
    /// </summary>
    /// <param name="provider">Whose tool.</param>
    /// <returns>The way.</returns>
    public ToolInstall Way(PromptProvider provider)
        => ways?.Invoke(provider) ?? (provider, windows) switch
        {
            (PromptProvider.Claude, false) => Shell("bash", "https://claude.ai/install.sh"),
            (PromptProvider.Claude, true) => PowerShell("https://claude.ai/install.ps1"),
            (PromptProvider.Codex, false) => Shell("sh", "https://chatgpt.com/codex/install.sh") with { Variables = new Dictionary<string, string> { ["CODEX_NON_INTERACTIVE"] = "1" } },
            (PromptProvider.Codex, true) => PowerShell("https://chatgpt.com/codex/install.ps1") with { Variables = new Dictionary<string, string> { ["CODEX_NON_INTERACTIVE"] = "1" } },
            (PromptProvider.Copilot, false) => Shell("bash", "https://gh.io/copilot-install"),
            (PromptProvider.Copilot, true) => new ToolInstall { Program = "winget", Before = ["install", "--id", "GitHub.Copilot", "--exact", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"] },
            (_, false) => Shell("bash", "https://opencode.ai/v2/install") with { After = ["--no-modify-path"] },
            (_, true) => new ToolInstall { Program = "npm", Before = ["install", "--global", "@opencode/cli"] }
        };

    private ToolInstall Shell(string program, string address)
        => new() { Program = program, Script = new Uri(address) };

    private ToolInstall PowerShell(string address)
        => new() { Program = "powershell", Before = ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File"], Script = new Uri(address) };

    private async Task<string> Download(Uri address, CancellationToken cancellation = default)
    {
        using HttpClient client = new() { Timeout = patience };

        try
        {
            string script = await client.GetStringAsync(address, cancellation);

            // Windows PowerShell only reads a file as UTF-8 when it says so.
            return windows ? $"\uFEFF{script}" : script;
        }
        catch (Exception exception) when (exception is HttpRequestException || exception is OperationCanceledException && !cancellation.IsCancellationRequested)
        {
            throw new PromptException(new PromptFailure { Kind = PromptFailureKind.Connection, Message = $"The installer could not be downloaded from {address.Host}: {exception.Message}", IsRetryable = true }, null, exception);
        }
    }
}
