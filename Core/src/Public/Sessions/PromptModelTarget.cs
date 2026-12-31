namespace Markwardt.LiveAi;

/// <summary>
/// Which model a session runs (<see cref="IPromptSessionConfiguration.Model" />): either a general one, said as a <see cref="PromptCapability" /> that works with every tool without knowing its models, or one named as <see cref="IPrompter.ListModels" /> reports it. A <see cref="PromptCapability" /> converts to a general target, so it can be assigned as it is.
/// </summary>
public sealed record PromptModelTarget
{
    [JsonConstructor]
    private PromptModelTarget(PromptCapability capability, string? name, string? version)
    {
        if (!Enum.IsDefined(capability))
        {
            throw new ArgumentOutOfRangeException(nameof(capability), capability, "The capability is not a defined value.");
        }

        Capability = capability;
        Name = name;
        Version = version;
    }

    /// <summary>
    /// Gets how capable the model is: for a general target the capability the model is chosen by, for a named one the capability that stands in when the tool no longer offers the model.
    /// </summary>
    public PromptCapability Capability { get; }

    /// <summary>
    /// Gets the name of the model, or <see langword="null" /> for a general target.
    /// </summary>
    public string? Name { get; }

    /// <summary>
    /// Gets the version of the named model to stay on, or <see langword="null" /> for the latest and for a general target.
    /// </summary>
    public string? Version { get; }

    /// <summary>
    /// Makes the general target of a capability.
    /// </summary>
    /// <param name="capability">How capable the model should be.</param>
    public static implicit operator PromptModelTarget(PromptCapability capability)
        => Capable(capability);

    /// <summary>
    /// Makes a general target, for which the library picks the model of the tool that fits when a prompt starts.
    /// </summary>
    /// <param name="capability">How capable the model should be.</param>
    /// <returns>The target.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The capability is not a defined value.</exception>
    public static PromptModelTarget Capable(PromptCapability capability)
        => new(capability, null, null);

    /// <summary>
    /// Makes a target that names a model.
    /// </summary>
    /// <param name="name">The model, by the <see cref="PromptModelChoice.Id" /> that <see cref="IPrompter.ListModels" /> reports or the <see cref="PromptModelVersion.ModelId" /> of one of its versions.</param>
    /// <param name="version">The <see cref="PromptModelVersion.Number" /> to stay on, or <see langword="null" /> for the latest.</param>
    /// <param name="fallback">The capability that stands in when the tool no longer offers the model, or <see langword="null" /> for the one the name implies (<c>opus</c> implies <see cref="PromptCapability.Strong" />), and <see cref="PromptCapability.Balanced" /> when it implies none.</param>
    /// <returns>The target.</returns>
    /// <exception cref="ArgumentException">The name is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The fallback is not a defined value.</exception>
    public static PromptModelTarget Named(string name, string? version = null, PromptCapability? fallback = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        string trimmed = name.Trim();
        return new(fallback ?? trimmed.CapabilityOf() ?? PromptCapability.Balanced, trimmed, string.IsNullOrWhiteSpace(version) ? null : version.Trim());
    }

    /// <inheritdoc />
    public override string ToString()
        => Name is null ? $"{Capability} capability" : Version is null ? Name : $"{Name} {Version}";
}
