namespace Markwardt.LiveAi;

/// <summary>
/// Keeps the processes of AI tools and of the commands an AI writes apart from the program that starts them.
/// </summary>
internal static class ProcessStartInfoExtensions
{
    // Waits in this program's group, so that what a terminal sends the program is still passed down, while nothing the child sends reaches back up.
    // Given an owner, it ends the child's group once that is no longer its parent: asked first, and by force a second later.
    private static readonly string waiter = """
        use POSIX ();
        delete $ENV{PERL_BADLANG} if shift;
        my $owner = shift;
        my $pid = fork // die "fork: $!\n";
        if (!$pid) {
            POSIX::setsid();
            exec { $ARGV[0] } @ARGV;
            print STDERR "$ARGV[0]: $!\n";
            exit 127;
        }
        for my $signal (qw(HUP INT QUIT TERM)) {
            $SIG{$signal} = sub { kill $signal, -$pid or kill $signal, $pid };
        }
        if ($owner) {
            my $asked;
            $SIG{ALRM} = sub {
                if (getppid != $owner) {
                    my $signal = $asked++ ? 'KILL' : 'TERM';
                    kill $signal, -$pid or kill $signal, $pid;
                }
                alarm 1;
            };
            alarm 1;
        }
        close STDIN;
        close STDOUT;
        close STDERR;
        waitpid $pid, 0;
        my $status = $?;
        if ($owner) {
            alarm 0;
            # A program may end by itself as its owner dies, which shows a moment after its input closes, and leave what it started.
            select(undef, undef, undef, 0.2) if kill 0, -$pid;
            kill 'KILL', -$pid if getppid != $owner;
        }
        exit($status & 127 ? 128 + ($status & 127) : $status >> 8);
        """;

    extension(ProcessStartInfo start)
    {
        /// <summary>
        /// Changes how the process is started, so that a signal it sends to its process group or its parent, or an event it sends to its console, does not reach this program; it restricts nothing else.
        /// </summary>
        /// <remarks>
        /// Outside Windows the program runs in a session of its own, below a process that waits for it: Perl, which also passes the signals that end a program on to it, or else the shell with <c>setsid</c>, which does not. On Windows it gets a hidden console of its own. A program that cannot be found, or a system with neither Perl nor <c>setsid</c>, is left as it is.
        /// <para>With <paramref name="isTied" />, the program also ends when this one is gone, however it went: Perl notices that and ends the program's whole group, and on Windows the caller puts the started process in a <see cref="IProcessJob" /> instead. A system without Perl has no such safeguard.</para>
        /// </remarks>
        /// <param name="isTied">Whether the program may not outlive this one.</param>
        /// <param name="perl">The path of Perl.</param>
        /// <param name="setsid">The path of <c>setsid</c>.</param>
        /// <returns>The same start information.</returns>
        public ProcessStartInfo Apart(bool isTied = false, string perl = "/usr/bin/perl", string setsid = "/usr/bin/setsid")
        {
            if (OperatingSystem.IsWindows())
            {
                start.CreateNoWindow = true;
                return start;
            }

            // A wrapper starts even when the program is missing, which would hide that from the caller.
            if (Find(start.FileName) is not { } program)
            {
                return start;
            }

            if (IsExecutable(perl))
            {
                // Perl complains about an unusable locale on the error output of the command; the mark has it removed again.
                bool quiet = start.Environment.TryAdd("PERL_BADLANG", "0");
                Wrap(start, perl, ["-e", waiter, "--", quiet ? "1" : "0", (isTied ? Environment.ProcessId : 0).ToString(CultureInfo.InvariantCulture), program]);
            }
            else if (IsExecutable(setsid))
            {
                Wrap(start, "/bin/sh", ["-c", "\"$0\" \"$@\"; exit $?", setsid, program]);
            }

            return start;
        }
    }

    private static void Wrap(ProcessStartInfo start, string wrapper, string[] before)
    {
        for (int index = 0; index < before.Length; index++)
        {
            start.ArgumentList.Insert(index, before[index]);
        }

        start.FileName = wrapper;
    }

    // Looks where Process.Start does: beside this program, in the current folder, then on the PATH.
    private static string? Find(string name)
    {
        if (Path.IsPathRooted(name))
        {
            return IsExecutable(name) ? name : null;
        }

        IEnumerable<string> folders = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        IEnumerable<string> local = new[] { Path.GetDirectoryName(Environment.ProcessPath) ?? string.Empty, Directory.GetCurrentDirectory() };
        return local.Concat(folders).Select(folder => Path.GetFullPath(Path.Combine(folder, name))).FirstOrDefault(IsExecutable);
    }

    private static bool IsExecutable(string path)
        => !OperatingSystem.IsWindows() && File.Exists(path) && (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
}
