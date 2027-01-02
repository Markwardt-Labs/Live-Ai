namespace Markwardt.LiveAi.Testing;

/// <summary>
/// The <see cref="IPromptTools" /> of a <see cref="FakePrompter" />, which installs nothing.
/// </summary>
public sealed class FakePromptTools : IPromptTools
{
    private readonly ConcurrentDictionary<PromptProvider, string?> paths = new();

    private readonly ConcurrentQueue<PromptProvider> installed = new();

    /// <summary>
    /// Gets or sets the lines <see cref="Install" /> reports: none by default.
    /// </summary>
    public IReadOnlyList<string> InstallerLines { get; set; } = [];

    /// <summary>
    /// Gets or sets why <see cref="Install" /> fails, or <see langword="null" />, the default, for it to succeed.
    /// </summary>
    public PromptFailure? InstallFailure { get; set; }

    /// <summary>
    /// Gets or sets the version of the tools, which is not known by default.
    /// </summary>
    public Version? Version { get; set; }

    /// <summary>
    /// Gets or sets the lowest version the tools are supported in, none by default, below which <see cref="Version" /> makes one too old.
    /// </summary>
    public Version? LowestVersion { get; set; }

    /// <summary>
    /// Gets the tools that were installed, in order.
    /// </summary>
    public IReadOnlyList<PromptProvider> Installed => [.. installed];

    /// <summary>
    /// Sets where a tool is.
    /// </summary>
    /// <param name="provider">Whose tool.</param>
    /// <param name="path">The full path, or <see langword="null" /> for a tool that is not installed.</param>
    /// <returns>This, for chaining.</returns>
    public FakePromptTools Place(PromptProvider provider, string? path)
    {
        paths[provider] = path;
        return this;
    }

    /// <inheritdoc />
    public string? Find(PromptProvider provider)
        => paths.GetOrAdd(provider, Usual);

    /// <inheritdoc />
    public Task<string> Install(PromptProvider provider, IProgress<string>? progress = null, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();

        foreach (string line in InstallerLines)
        {
            progress?.Report(line);
        }

        if (InstallFailure is { } failure)
        {
            throw new PromptException(failure);
        }

        installed.Enqueue(provider);
        return Task.FromResult(paths.AddOrUpdate(provider, Usual, (known, path) => path ?? Usual(known))!);
    }

    private string Usual(PromptProvider provider)
        => $"/usr/bin/{(provider == PromptProvider.Local ? "opencode" : provider.ToString().ToLowerInvariant())}";
}
