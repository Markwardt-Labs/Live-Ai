namespace Markwardt.LiveAi.Tests;

/// <summary>
/// Reads the files a process is started with.
/// </summary>
internal static class StartFiles
{
    extension(ProcessStartInfo start)
    {
        /// <summary>
        /// Reads the file an option names.
        /// </summary>
        /// <param name="option">The option, which the path follows.</param>
        /// <returns>The content.</returns>
        public string FileOf(string option)
            => File.ReadAllText(start.ArgumentList[start.ArgumentList.IndexOf(option) + 1]);
    }
}
