namespace Markwardt.LiveAi;

/// <summary>
/// What the processes of every tool need when they end.
/// </summary>
internal static class ProcessExtensions
{
    extension(Process process)
    {
        /// <summary>
        /// Gets a value indicating whether the process has ended or was disposed.
        /// </summary>
        public bool IsGone
        {
            get
            {
                try
                {
                    return process.HasExited;
                }
                catch (InvalidOperationException)
                {
                    return true;
                }
            }
        }

        /// <summary>
        /// Closes the standard input of the process, which tells a tool that nothing more comes. It never throws: a process that ended has none, and a write that is still under way holds it, in which case the process has to be ended.
        /// </summary>
        public void CloseInput()
        {
            try
            {
                process.StandardInput.Close();
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException)
            {
            }
        }

        /// <summary>
        /// Ends the process at once, with everything it started. It never throws, as the process may have ended or been disposed meanwhile.
        /// </summary>
        public void End()
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or AggregateException)
            {
            }
        }
    }
}
