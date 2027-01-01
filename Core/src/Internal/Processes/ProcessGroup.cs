namespace Markwardt.LiveAi;

/// <summary>
/// Everything a command started and that did not leave its process group, also what runs on after the command has ended. On Windows it is a job.
/// </summary>
internal interface IProcessGroup
{
    /// <summary>
    /// Gets a value indicating whether something of a command that has ended still runs.
    /// </summary>
    bool IsRunning { get; }

    /// <summary>
    /// Ends everything in the group.
    /// </summary>
    void End();

    /// <summary>
    /// Lets go of what is only needed while the command runs, or of everything when nothing of the group runs any more.
    /// </summary>
    void Settle();
}

/// <inheritdoc />
/// <param name="file">The file the command writes the number of its group to, which is that of the process that leads it.</param>
internal sealed class ProcessGroup(string file) : IProcessGroup
{
    [DllImport("libc", EntryPoint = "kill")]
    private static extern int Signal(int process, int signal);

    private readonly int kill = 9;

    private readonly object gate = new();

    private readonly ProcessJob job = new();

    private int leader;

    /// <inheritdoc />
    /// <remarks>The system gives the number of a group to no new process while anything is left in it. So where a process has the number after the command ended, the group is gone and the number is someone else's.</remarks>
    public bool IsRunning => OperatingSystem.IsWindows() ? job.IsActive : Leader is > 1 and int number && Signal(number, 0) != 0 && Signal(-number, 0) == 0;

    private int Leader
    {
        get
        {
            lock (gate)
            {
                try
                {
                    if (leader == 0 && File.Exists(file) && int.TryParse(File.ReadAllText(file), NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out int number))
                    {
                        leader = number;
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }

                return leader;
            }
        }
    }

    /// <summary>
    /// Adds the process of the command right after its start, which only Windows needs.
    /// </summary>
    /// <param name="process">The process.</param>
    public void Add(Process process)
        => job.Add(process);

    /// <inheritdoc />
    public void End()
    {
        if (OperatingSystem.IsWindows())
        {
            job.End();
        }
        else if (Leader is > 1 and int number)
        {
            _ = Signal(-number, kill);
        }
    }

    /// <inheritdoc />
    public void Settle()
    {
        _ = Leader;

        if (OperatingSystem.IsWindows() && !job.IsActive)
        {
            job.End();
        }

        try
        {
            File.Delete(file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
