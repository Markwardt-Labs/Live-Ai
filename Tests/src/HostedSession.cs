namespace Markwardt.LiveAi.Tests;

/// <summary>
/// What a <see cref="HostProgram" /> needs to hold a session with a tool that a test set up.
/// </summary>
public sealed record HostedSession
{
    public required PromptProvider Provider { get; init; }

    public required bool IsInstalled { get; init; }

    public required string Command { get; init; }

    public required string State { get; init; }

    public string? Model { get; init; }

    public required PromptSetup Setup { get; init; }

    public required string Data { get; init; }

    public required string Busy { get; init; }
}
