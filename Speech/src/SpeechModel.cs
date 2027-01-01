namespace Markwardt.LiveAi.Speech;

/// <summary>
/// A Whisper model, from the fastest to the most exact.
/// </summary>
public enum SpeechModel
{
    /// <summary>The smallest and fastest (about 75 MB).</summary>
    Tiny,

    /// <summary>Good enough for clear dictation (about 140 MB).</summary>
    Base,

    /// <summary>More exact, and slower (about 470 MB).</summary>
    Small,

    /// <summary>Slow without a fast processor (about 1.5 GB).</summary>
    Medium,

    /// <summary>The most exact and the slowest (about 3 GB).</summary>
    Large
}
