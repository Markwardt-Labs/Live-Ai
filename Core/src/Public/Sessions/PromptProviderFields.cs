namespace Markwardt.LiveAi;

/// <summary>
/// What an application keeps of one provider in a <see cref="PromptProviderChoice" />. What is <see langword="null" /> is not set.
/// </summary>
public sealed record PromptProviderFields
{
    /// <summary>
    /// Gets the folder of the account, or <see langword="null" /> for the machine's own sign-in.
    /// </summary>
    public string? Account { get; init; }

    /// <summary>
    /// Gets the API key, or for Copilot the GitHub token.
    /// </summary>
    public string? ApiKey { get; init; }

    /// <summary>
    /// Gets the address of the API, or for local models that of the server.
    /// </summary>
    public Uri? Address { get; init; }

    /// <summary>
    /// Gets the model, which for local models has to be a named one.
    /// </summary>
    public PromptModelTarget? Model { get; init; }

    /// <summary>
    /// Gets the effort.
    /// </summary>
    public PromptEffortTarget? Effort { get; init; }

    /// <summary>
    /// Describes the members for <see cref="object.ToString" />, with the API key hidden, so it does not end up in a log or a failure message.
    /// </summary>
    /// <param name="builder">Receives the text.</param>
    /// <returns><see langword="true" />, since members were written.</returns>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Account = ").Append(Account);
        builder.Append(", ApiKey = ").Append(ApiKey is null ? string.Empty : "***");
        builder.Append(", Address = ").Append(Address);
        builder.Append(", Model = ").Append(Model);
        builder.Append(", Effort = ").Append(Effort);
        return true;
    }
}
