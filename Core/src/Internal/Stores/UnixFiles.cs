namespace Markwardt.LiveAi;

/// <summary>
/// Reads what .NET does not tell about a file outside Windows.
/// </summary>
internal static class UnixFiles
{
    extension(string path)
    {
        /// <summary>
        /// Reads what kind of file is at the path, following links, and who owns it. It does not open the file, which for a named pipe would wait for the other end.
        /// </summary>
        /// <returns>Whether it is a regular file, and its user and group; <see langword="null" /> on Windows and when nothing is there.</returns>
        public (bool IsRegular, int User, int Group)? ReadStatus()
        {
            if (OperatingSystem.IsWindows())
            {
                return null;
            }

            int[] status = new int[64];

            // The kind of a file is the part of its mode that UnixFileMode leaves out.
            return Status(path, status) == 0 ? ((status[1] & 0xF000) == 0x8000, status[2], status[3]) : null;
        }
    }

    extension(SafeFileHandle source)
    {
        /// <summary>
        /// Gives an empty file the content of this one without writing it, which a file system with copy on write (Btrfs, XFS, or a container on one) can do.
        /// </summary>
        /// <param name="target">The empty file, open for writing.</param>
        /// <returns>Whether it was done; if not, nothing has changed and the content has to be copied.</returns>
        public bool TryCloneTo(SafeFileHandle target)
        {
            nuint clone = 0x40049409;

            return OperatingSystem.IsLinux() && Control(target, clone, source) == 0;
        }
    }

    [DllImport("libc", EntryPoint = "ioctl")]
    private static extern int Control(SafeFileHandle target, nuint request, SafeFileHandle source);

    // The runtime's own call, which has one layout on every system (flags, mode, user, group, then sizes and times), unlike that of the C library.
    [DllImport("libSystem.Native", EntryPoint = "SystemNative_Stat")]
    private static extern int Status([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [Out] int[] status);
}
