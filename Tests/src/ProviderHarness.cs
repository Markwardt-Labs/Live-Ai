namespace Markwardt.LiveAi.Tests;

/// <summary>
/// One provider as the shared suite drives it: the tool (a stand-in, or the installed one with a <see cref="ScriptedModel" />) and what can be seen of it. What the AI does with a prompt is said by the marker in it: <c>mk-say-x</c> is answered <c>re:mk-say-x</c>, <c>mk-hold-x</c> keeps the AI busy until it is interrupted or until input has been added and <see cref="Release" /> is called, <c>mk-json-x</c> is answered with the structured output <c>{"word":"mk-json-x"}</c>, <c>mk-mend-x</c> with a structured output that does not fit until a correction is asked for, when it is <c>{"word":"mended"}</c>, <c>mk-wrong-x</c> with one that never fits, <c>mk-fail-x</c> makes the model fail, <c>mk-auth-x</c> makes it refuse the sign in for good and <c>mk-flaky-x</c> makes it refuse once, in a way that passes, and then answer <c>re:mk-flaky-x</c>. <c>mk-note-x</c> makes a Claude model write the note <c>note:mk-note-x</c> before it calls the gate tool, and with the installed tools <c>mk-find-x</c> makes the AI search the web and <c>mk-asks-x</c> ask the user.
/// </summary>
internal abstract class ProviderHarness : IAsyncDisposable
{
    protected ProviderHarness()
    {
        Gate = PromptTool.Create<GateInput, string>("gate", "Waits until the test lets it go.", Wait);
        Bulk = PromptTool.Create<GateInput, string>("bulk", "Gives a very long result.", (_, _) => Task.FromResult(LongResult));
    }

    public TempFolder Temp { get; } = new();

    public PromptTool Gate { get; }

    public PromptTool Bulk { get; }

    /// <summary>
    /// Gets a result of about 200,000 characters in numbered lines, far longer than any tool lets through by itself.
    /// </summary>
    public string LongResult { get; } = string.Join('\n', Enumerable.Range(1, 4000).Select(number => $"row {number:D5} {new string('x', 40)}"));

    public int Waiting { get; private set; }

    public bool IsBusy => File.Exists(Temp.Combine("busy"));

    public abstract IPromptEngine Engine { get; }

    public abstract PromptSetup Setup(string workspace);

    /// <summary>
    /// Describes a session with this tool for a <see cref="HostProgram" />.
    /// </summary>
    public abstract HostedSession Host(string workspace);

    /// <summary>
    /// Reads the markers of the user's inputs in the conversation the AI was last given, oldest first.
    /// </summary>
    public abstract IReadOnlyList<string> Seen();

    /// <summary>
    /// Leaves the model of an installed tool unanswering from now on, so that a tool that goes on is still there when looked for.
    /// </summary>
    public virtual void Stall()
    {
    }

    /// <summary>
    /// Reads everything the AI was given, as the tool was sent it, to find in it what was told besides the prompts.
    /// </summary>
    public abstract string Given();

    /// <summary>
    /// Checks that the tool was left with nothing but the library's tools, for a session without a shell and without the web.
    /// </summary>
    public abstract Task CheckLockdown();

    /// <summary>
    /// Checks that a long result of a tool reaches the model whole: a stand-in by what it was started with, and the installed tool by asking it for one.
    /// </summary>
    public abstract Task CheckLongResults(IPromptSession session);

    /// <summary>
    /// Makes the next compaction get nowhere until <see cref="ResumeCompaction" />.
    /// </summary>
    /// <returns>Tells whether the compaction is under way.</returns>
    /// <summary>
    /// Checks that a session with a search of the application's own has no search of its tool's: a stand-in by what it was started with, and the installed tool by having it search.
    /// </summary>
    public virtual Task CheckOwnSearch(IPromptSession session, RecordingSearch search)
        => Task.CompletedTask;

    /// <summary>
    /// Checks that the AI itself can put a question with options to the user, with the installed tool by having it do so.
    /// </summary>
    public virtual Task CheckQuestions(IPromptSession session)
        => Task.CompletedTask;

    public virtual Func<bool> HoldCompaction()
    {
        Freeze();
        return () => true;
    }

    public virtual void ResumeCompaction()
    {
    }

    /// <summary>
    /// Makes the compactions from now on fail.
    /// </summary>
    public virtual void BreakCompaction()
        => File.WriteAllText(Temp.Combine("broken"), string.Empty);

    public virtual Task Crash()
    {
        foreach (int pid in Pids())
        {
            Kill(pid);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Stops the tool's processes where they are, so that they answer nothing, an interrupt included.
    /// </summary>
    public void Freeze()
    {
        using Process stop = Process.Start("kill", ["-STOP", .. Processes().Where(Alive).Select(pid => pid.ToString(CultureInfo.InvariantCulture))]);
        stop.WaitForExit();
    }

    public void Release()
        => File.WriteAllText(Temp.Combine("release"), string.Empty);

    public void Reset()
    {
        File.Delete(Temp.Combine("busy"));
        File.Delete(Temp.Combine("release"));
    }

    public IReadOnlyList<int> Pids()
        => File.Exists(Temp.Combine("pids.txt")) ? [.. File.ReadAllLines(Temp.Combine("pids.txt")).Select(line => int.Parse(line, CultureInfo.InvariantCulture))] : [];

    /// <summary>
    /// Lists the processes that were started and everything they started, to be checked for being gone.
    /// </summary>
    public IReadOnlyList<int> Processes()
    {
        int[] started = [.. Pids().Where(Alive)];
        return [.. started.Concat(started.SelectMany(Descendants)).Concat(Pids()).Distinct()];
    }

    /// <summary>
    /// Lists the processes below one.
    /// </summary>
    public IReadOnlyList<int> Descendants(int root)
    {
        ILookup<int, int> children = Directory.EnumerateDirectories("/proc")
            .Select(folder => int.TryParse(Path.GetFileName(folder), out int pid) ? (Pid: pid, Parent: Parent(pid)) : (Pid: 0, Parent: 0))
            .Where(process => process.Pid > 0)
            .ToLookup(process => process.Parent, process => process.Pid);
        List<int> found = [.. children[root]];

        for (int index = 0; index < found.Count; index++)
        {
            found.AddRange(children[found[index]]);
        }

        return found;
    }

    public bool Alive(int pid)
        => Stat(pid) is [not ("Z" or "X"), ..];

    public virtual ValueTask DisposeAsync()
    {
        foreach (int pid in Pids().Where(Alive))
        {
            Kill(pid);
        }

        Temp.Dispose();
        return ValueTask.CompletedTask;
    }

    private void Kill(int pid)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            process.Kill(true);
            process.WaitForExit(5000);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
        }
    }

    private int Parent(int pid)
        => Stat(pid) is [_, string parent, ..] ? int.Parse(parent, CultureInfo.InvariantCulture) : 0;

    // The fields of /proc/<pid>/stat after the name of the program, which may itself hold spaces.
    private string[] Stat(int pid)
    {
        try
        {
            string stat = File.ReadAllText($"/proc/{pid}/stat");
            return stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private async Task<string> Wait(GateInput input, CancellationToken cancellation = default)
    {
        Waiting++;

        try
        {
            await File.WriteAllTextAsync(Temp.Combine("busy"), string.Empty, cancellation);

            while (!File.Exists(Temp.Combine("release")))
            {
                await Task.Delay(20, cancellation);
            }

            return "released";
        }
        finally
        {
            Waiting--;
        }
    }

    private sealed record GateInput;
}
