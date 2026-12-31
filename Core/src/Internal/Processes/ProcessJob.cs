namespace Markwardt.LiveAi;

/// <summary>
/// Ties processes to this program on Windows, so that the system ends them, with everything they start, when this program is gone. Elsewhere <see cref="ProcessStartInfoExtensions" /> does that.
/// </summary>
internal interface IProcessJob
{
    /// <summary>
    /// Adds a started process. Does nothing outside Windows, or when the system refuses.
    /// </summary>
    /// <param name="process">The process.</param>
    void Add(Process process);
}

/// <inheritdoc />
/// <remarks>The job is never closed: the system closes it when this program ends, which is what ends the processes in it.</remarks>
internal sealed class ProcessJob : IProcessJob
{
    private readonly Lazy<nint> job;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProcessJob" /> class.
    /// </summary>
    public ProcessJob()
        => job = new(Create);

    /// <summary>
    /// Gets the job of this program, as one is enough for all of its processes.
    /// </summary>
    public static IProcessJob Shared { get; } = new ProcessJob();

    /// <inheritdoc />
    public void Add(Process process)
    {
        if (!OperatingSystem.IsWindows() || job.Value == 0)
        {
            return;
        }

        try
        {
            AssignProcessToJobObject(job.Value, process.Handle);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            // It ended already.
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateJobObject(nint attributes, string? name);

    [DllImport("kernel32.dll")]
    private static extern bool SetInformationJobObject(nint job, int kind, ref ExtendedLimits information, int length);

    [DllImport("kernel32.dll")]
    private static extern bool AssignProcessToJobObject(nint job, nint process);

    private nint Create()
    {
        nint created = CreateJobObject(0, null);

        // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE, set through JobObjectExtendedLimitInformation.
        ExtendedLimits limits = new() { Basic = new BasicLimits { Flags = 0x2000 } };
        return created != 0 && SetInformationJobObject(created, 9, ref limits, Marshal.SizeOf<ExtendedLimits>()) ? created : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long ProcessTime;
        public long JobTime;
        public uint Flags;
        public nuint MinimumWorkingSet;
        public nuint MaximumWorkingSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public ulong ReadOperations;
        public ulong WriteOperations;
        public ulong OtherOperations;
        public ulong ReadBytes;
        public ulong WriteBytes;
        public ulong OtherBytes;
        public nuint ProcessMemory;
        public nuint JobMemory;
        public nuint PeakProcessMemory;
        public nuint PeakJobMemory;
    }
}
