namespace Markwardt.LiveAi.Tests;

/// <summary>
/// The workspace folders that sessions over a mocked store are given, in one folder that is removed when the tests end.
/// </summary>
public static class TestWorkspaces
{
    private static readonly string root = Made();

    /// <summary>
    /// Gets the folder of a session.
    /// </summary>
    /// <param name="id">The identifier of the session.</param>
    /// <returns>The full path.</returns>
    public static string Of(Guid id)
        => Path.Combine(root, id.ToString("N"));

    private static string Made()
    {
        TempFolder folder = new();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => folder.Dispose();
        return folder.Path;
    }
}
