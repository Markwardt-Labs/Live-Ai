namespace Markwardt.LiveAi;

/// <summary>
/// The names of the two places besides the workspace that the files of a session (<see cref="IPromptSession.Workspace" />) have, which are the first part of a path in them, such as <c>.liveai-session/notes.txt</c>.
/// </summary>
public static class PromptStorageNames
{
    /// <summary>
    /// Gets the name of the session storage: it is kept in memory and in files the library manages, is empty when the session starts, and is lost when the session ends.
    /// </summary>
    public static string Session => ".liveai-session";

    /// <summary>
    /// Gets the name of the temporary folder of the session, a real folder outside the workspace (the library's own, or one the application chose with <see cref="PromptSessionOptions.TempFolder" />) where the AI and the commands it runs put data that is wanted for a while, and where what the AI downloads goes: what was not used for the retention of <see cref="PromptStorageSettings" /> is removed, and all of it when the session ends. Commands of the shell tool have its path in the environment variable <c>LIVEAI_TEMP</c>.
    /// </summary>
    public static string Temp => ".liveai-temp";
}
