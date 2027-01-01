namespace Markwardt.LiveAi;

/// <summary>
/// The first line of the program that works on files elsewhere, which it writes before it is asked anything.
/// </summary>
/// <param name="Name">The name of the program.</param>
/// <param name="Protocol">The version of what is sent and answered, which has to be that of the library.</param>
internal sealed record FileGreeting(string Name, int Protocol)
{
    /// <summary>
    /// Gets the greeting of this version.
    /// </summary>
    public static FileGreeting Current { get; } = new("Markwardt.LiveAi.Files", 1);
}
