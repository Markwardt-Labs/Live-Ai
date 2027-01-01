namespace Markwardt.LiveAi;

/// <summary>
/// The names of the library's own tools besides the file tools, in one place because the descriptions of the tools name each other.
/// </summary>
internal static class LibraryToolNames
{
    /// <summary>
    /// Gets the name of the tool that runs shell commands.
    /// </summary>
    public static string Shell => "shell";

    /// <summary>
    /// Gets the name of the tool that asks the user a question.
    /// </summary>
    public static string Ask => "ask_user";

    /// <summary>
    /// Gets the name of the tool that shows the AI an image.
    /// </summary>
    public static string Image => "view_image";

    /// <summary>
    /// Gets the name of the tool that fetches a web page.
    /// </summary>
    public static string Fetch => "fetch_url";

    /// <summary>
    /// Gets the name of the tool that downloads a file into a store.
    /// </summary>
    public static string Download => "download_url";

    /// <summary>
    /// Gets the name of the tool that searches the web.
    /// </summary>
    public static string Search => "search_web";

    /// <summary>
    /// Gets the name of the tool that makes images.
    /// </summary>
    public static string GenerateImage => "generate_image";

    /// <summary>
    /// Gets the name of the tool that tells the time.
    /// </summary>
    public static string Time => "current_time";

    /// <summary>
    /// Gets the name of the tool that finds tools.
    /// </summary>
    public static string ToolSearch => "tool_search";

    /// <summary>
    /// Gets the name of the tool that hands a task to a helper.
    /// </summary>
    public static string Delegate => "delegate";

    /// <summary>
    /// Gets the name of the tool that waits for background tasks.
    /// </summary>
    public static string TaskWait => "task_wait";

    /// <summary>
    /// Gets the name of the tool that reads the output of a background command.
    /// </summary>
    public static string TaskOutput => "task_output";

    /// <summary>
    /// Gets the name of the tool that stops a background task.
    /// </summary>
    public static string TaskStop => "task_stop";

    /// <summary>
    /// Gets the name of the tool that answers a request added to running work.
    /// </summary>
    public static string Respond => "respond";
}
