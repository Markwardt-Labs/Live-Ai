namespace Markwardt.LiveAi;

/// <summary>
/// How much effort the model of a session puts into each prompt (<see cref="IPromptSessionConfiguration.Effort" />): either a general <see cref="PromptEffort" /> that works with every model, or a level by the name the tool has for it. A <see cref="PromptEffort" /> converts to a general target, so it can be assigned as it is.
/// </summary>
public sealed record PromptEffortTarget
{
    /// <summary>
    /// Makes the general target of an effort.
    /// </summary>
    /// <param name="effort">How much effort the model should put into each prompt.</param>
    public static implicit operator PromptEffortTarget(PromptEffort effort)
        => At(effort);

    /// <summary>
    /// Makes a general target, which the library maps to the nearest level the chosen model offers.
    /// </summary>
    /// <param name="effort">How much effort the model should put into each prompt.</param>
    /// <returns>The target.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The effort is not a defined value.</exception>
    public static PromptEffortTarget At(PromptEffort effort)
        => Enum.IsDefined(effort) ? new(effort, null) : throw new ArgumentOutOfRangeException(nameof(effort), effort, "The effort is not a defined value.");

    /// <summary>
    /// Makes a target that names a level (<c>low</c>, <c>xhigh</c>, <c>ultra</c>; see <see cref="PromptModelVersion.Efforts" />). A model that does not offer the level runs the next one below it that it does offer, or its lowest when there is none below.
    /// </summary>
    /// <param name="level">The name of the level.</param>
    /// <returns>The target.</returns>
    /// <exception cref="ArgumentException">The name is blank.</exception>
    public static PromptEffortTarget Named(string level)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(level);
        return new(null, level.Trim());
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PromptEffortTarget" /> class.
    /// </summary>
    /// <param name="effort">The general effort, or <see langword="null" /> for a named level.</param>
    /// <param name="level">The name of the level, or <see langword="null" /> for a general effort.</param>
    [JsonConstructor]
    internal PromptEffortTarget(PromptEffort? effort, string? level)
    {
        Effort = effort;
        Level = level;
    }

    /// <summary>
    /// Gets the general effort, or <see langword="null" /> for a named level.
    /// </summary>
    public PromptEffort? Effort { get; }

    /// <summary>
    /// Gets the name of the level, or <see langword="null" /> for a general effort.
    /// </summary>
    public string? Level { get; }

    /// <inheritdoc />
    public override string ToString()
        => Level ?? $"{Effort} effort";
}
