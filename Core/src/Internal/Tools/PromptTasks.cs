namespace Markwardt.LiveAi;

/// <summary>
/// The background tasks of one session: shell commands and helper AIs that run while the AI that started them goes on, which it checks on, waits for and stops with the task tools.
/// </summary>
internal interface IPromptTasks : IAsyncDisposable
{
    /// <summary>
    /// Occurs when a task was started, before it can end.
    /// </summary>
    event Action<string, string>? Started;

    /// <summary>
    /// Occurs when a task has ended, before a wait for it returns.
    /// </summary>
    event Action<PromptTaskEvent>? Ended;

    /// <summary>
    /// Gets what runs the commands of the session elsewhere, or <see langword="null" /> to run them here.
    /// </summary>
    IToolProcessStarter? Starter { get; }

    /// <summary>
    /// Gets the variables the application sets or removes for the commands, or <see langword="null" /> for none.
    /// </summary>
    IReadOnlyDictionary<string, string?>? Variables { get; }

    /// <summary>
    /// Gets a value indicating whether a task is running.
    /// </summary>
    bool IsBusy { get; }

    /// <summary>
    /// Starts a shell command that keeps running after this call returns.
    /// </summary>
    /// <param name="workingFolder">The folder to run in.</param>
    /// <param name="command">The command line.</param>
    /// <param name="seconds">How long the command may run before it is stopped.</param>
    /// <param name="workspaceFolder">The workspace folder of the session, or <see langword="null" /> when it is the folder to run in.</param>
    /// <returns>The text the AI is told: the identifier of the task and how to follow it.</returns>
    /// <exception cref="InvalidOperationException">The command could not be started or too many tasks run.</exception>
    string StartCommand(string workingFolder, string command, int seconds, string? workspaceFolder = null);

    /// <summary>
    /// Tells the session that a command is running, which the foreground commands of the shell tool do for as long as they run, and the background commands do by themselves.
    /// </summary>
    /// <returns>The hold, which is disposed when the command ends.</returns>
    ICommandHold Hold();

    /// <summary>
    /// Remembers what a command that has ended left running, which is ended when the session closes.
    /// </summary>
    /// <param name="group">Everything the command started, or <see langword="null" /> when that is not known.</param>
    void Keep(IProcessGroup? group);

    /// <summary>
    /// Starts a helper that keeps working after this call returns.
    /// </summary>
    /// <param name="description">What the helper was asked, for the lists the AI reads.</param>
    /// <param name="run">The work; it is cancelled when the task is stopped or the session ends.</param>
    /// <returns>The text the AI is told: the identifier of the task and how to follow it.</returns>
    /// <exception cref="InvalidOperationException">Too many tasks run.</exception>
    string StartHelper(string description, Func<CancellationToken, Task<string>> run);

    /// <summary>
    /// Waits until a task that was not reported yet has finished, or the time is up, and tells the state of the tasks.
    /// </summary>
    /// <param name="ids">The tasks to wait for, or <see langword="null" /> for all of them.</param>
    /// <param name="timeoutSeconds">How long to wait at most; zero only reports.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The report: each task that finished since the last report with its result, and each task that runs with how long and its latest output.</returns>
    /// <exception cref="InvalidOperationException">An identifier is unknown.</exception>
    Task<string> Wait(IReadOnlyList<string>? ids, int timeoutSeconds, CancellationToken cancellation);

    /// <summary>
    /// Reads the output of a command task.
    /// </summary>
    /// <param name="id">The task.</param>
    /// <param name="lines">The most lines to return, counted from the end.</param>
    /// <returns>The output.</returns>
    /// <exception cref="InvalidOperationException">The identifier is unknown or the task is a helper, which has no output before it ends.</exception>
    string Output(string id, int lines);

    /// <summary>
    /// Stops a task.
    /// </summary>
    /// <param name="id">The task.</param>
    /// <returns>What happened.</returns>
    /// <exception cref="InvalidOperationException">The identifier is unknown.</exception>
    string Stop(string id);

    /// <summary>
    /// Stops every task that runs, without waiting for them to end.
    /// </summary>
    /// <returns>The identifier and the description of each task that was running.</returns>
    IReadOnlyList<(string Id, string Description)> StopAll();

    /// <summary>
    /// Stops every task and ends whatever commands left running, and waits for it, so that nothing that was started until now changes a file any more.
    /// </summary>
    /// <returns>The identifier and the description of each task that was running.</returns>
    Task<IReadOnlyList<(string Id, string Description)>> Clear();

    /// <summary>
    /// Takes the reports of the tasks that ended by themselves and that the AI was not told of, which count as told from then on.
    /// </summary>
    /// <returns>A report of each, with its result.</returns>
    IReadOnlyList<string> TakeUnreported();

    /// <summary>
    /// Leaves the tasks that have ended by now out of <see cref="TakeUnreported" />. The task tools still tell of them.
    /// </summary>
    void Mute();
}

/// <inheritdoc />
/// <param name="time">The clock the times of the tasks, their time limits and the waits run on, or <see langword="null" /> for the system's.</param>
/// <param name="hold">Called when a command starts, and the hold it returns is disposed when the command ends, or <see langword="null" /> for none.</param>
/// <param name="starter">Gives the starter that runs the commands elsewhere, or <see langword="null" /> to run them here.</param>
/// <param name="issued">How many identifiers were given out before, so that none is given again.</param>
/// <param name="live">Gives what takes the output of a command as it comes, by the identifier of its task, or <see langword="null" /> when nobody does.</param>
/// <param name="variables">What the application sets or removes for the commands, or <see langword="null" /> for none.</param>
internal sealed class PromptTasks(TimeProvider? time = null, Func<ICommandHold>? hold = null, Func<IToolProcessStarter?>? starter = null, int issued = 0, Func<string, ILiveOutput>? live = null, IReadOnlyDictionary<string, string?>? variables = null) : IPromptTasks
{
    private readonly TimeProvider clock = time ?? TimeProvider.System;

    private readonly object gate = new();

    private readonly Dictionary<string, BackgroundTask> tasks = [];

    private readonly List<IProcessGroup> left = [];

    private readonly ShellProcess shell = new(starter, variables);

    private readonly int limit = 16;

    private readonly int keepEnded = 20;

    private readonly int tailLines = 8;

    private readonly int reportLines = 100;

    private readonly int maximumWait = 3600;

    private readonly TimeSpan batchGrace = TimeSpan.FromMilliseconds(300);

    private int counter = issued;

    private bool closed;

    /// <inheritdoc />
    public event Action<string, string>? Started;

    /// <inheritdoc />
    public event Action<PromptTaskEvent>? Ended;

    /// <inheritdoc />
    public IToolProcessStarter? Starter => starter?.Invoke();

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string?>? Variables => variables;

    /// <inheritdoc />
    public bool IsBusy
    {
        get
        {
            lock (gate)
            {
                return tasks.Values.Any(task => !task.IsEnded);
            }
        }
    }

    /// <inheritdoc />
    public string StartCommand(string workingFolder, string command, int seconds, string? workspaceFolder = null)
    {
        BackgroundTask task = Register(command);
        ShellOutput output = new();
        task.Output = output;

        ICommandHold held = Hold();

        try
        {
            IShellCommand running = shell.Start(workingFolder, command, workspaceFolder, held.TempFolder);
            Started?.Invoke(task.Id, task.Description);
            task.Live = live?.Invoke(task.Id);
            _ = Run(task, running, output, seconds, held);
        }
        catch
        {
            held.Dispose();
            Forget(task);
            throw;
        }

        return $"Started {task.Id} in the background. It keeps running while you do other things. {Follow()}";
    }

    /// <inheritdoc />
    public ICommandHold Hold()
        => hold?.Invoke() ?? new CommandHold();

    /// <inheritdoc />
    public void Keep(IProcessGroup? group)
    {
        if (group is null)
        {
            return;
        }

        bool ends;

        lock (gate)
        {
            // One that is empty is forgotten at once, as its number can be given out again.
            foreach (IProcessGroup empty in left.Where(other => !other.IsRunning).ToList())
            {
                empty.Settle();
                left.Remove(empty);
            }

            ends = closed || !group.IsRunning;

            if (!ends)
            {
                left.Add(group);
            }
        }

        if (ends)
        {
            // It is empty, or its command was cut off from the process that waited for it, or there is no session left.
            group.End();
        }
    }

    /// <inheritdoc />
    public string StartHelper(string description, Func<CancellationToken, Task<string>> run)
    {
        BackgroundTask task = Register(description);
        task.IsHelper = true;
        Started?.Invoke(task.Id, task.Description);
        _ = Run(task, run);
        return $"Started {task.Id} in the background: a helper works on the task and keeps going while you do other things. {Follow()}";
    }

    /// <inheritdoc />
    public async Task<string> Wait(IReadOnlyList<string>? ids, int timeoutSeconds, CancellationToken cancellation)
    {
        List<BackgroundTask> watched = Select(ids);

        if (watched.Count == 0)
        {
            return "There are no background tasks to wait for.";
        }

        using CancellationTokenSource waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        Task timeUp = Task.Delay(TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 0, maximumWait)), clock, waiting.Token).ContinueWith(static _ => { }, CancellationToken.None);

        try
        {
            while (true)
            {
                List<Task> running = [.. watched.Where(task => !task.IsEnded).Select(task => task.Completion.Task)];

                if (timeUp.IsCompleted || running.Count == 0 || watched.Any(task => task.IsEnded && !task.IsReported))
                {
                    break;
                }

                ToolCallScope.Waits();
                await Task.WhenAny(running.Append(timeUp));
            }
        }
        finally
        {
            await waiting.CancelAsync();
        }

        cancellation.ThrowIfCancellationRequested();

        if (watched.Any(task => task.IsEnded && !task.IsReported) && watched.Any(task => !task.IsEnded))
        {
            await Task.Delay(batchGrace, clock, cancellation);
        }

        await Task.WhenAll(watched.Where(task => task.IsEnded).Select(task => task.Completion.Task)).WaitAsync(cancellation);
        string report = Report(watched);

        lock (gate)
        {
            Prune();
        }

        return report;
    }

    /// <inheritdoc />
    public string Output(string id, int count)
    {
        BackgroundTask task = Find(id);

        if (task.Output is not { } output)
        {
            throw new InvalidOperationException($"{id} is a helper, which has no output before it ends; wait for it with task_wait.");
        }

        string text = output.Tail(Math.Clamp(count, 1, 10000));
        return text.Length == 0 ? $"({id} has written nothing yet)" : text;
    }

    /// <inheritdoc />
    public string Stop(string id)
    {
        BackgroundTask task = Find(id);

        if (task.IsEnded)
        {
            return $"{id} had already ended.";
        }

        task.IsStopped = true;
        task.Cancel();
        return $"Stopping {id}.";
    }

    /// <inheritdoc />
    public IReadOnlyList<(string Id, string Description)> StopAll()
    {
        List<BackgroundTask> running;

        lock (gate)
        {
            running = [.. tasks.Values.Where(task => !task.IsEnded)];
        }

        foreach (BackgroundTask task in running)
        {
            task.IsStopped = true;
            task.Cancel();
        }

        return [.. running.OrderBy(task => task.Number).Select(task => (task.Id, task.Description))];
    }

    /// <inheritdoc />
    public IReadOnlyList<string> TakeUnreported()
    {
        lock (gate)
        {
            List<BackgroundTask> ended = [.. tasks.Values.Where(task => task.IsEnded && !task.IsReported && !task.IsStopped && !task.IsMuted).OrderBy(task => task.Number)];

            foreach (BackgroundTask task in ended)
            {
                task.IsReported = true;
            }

            return [.. ended.Select(task => $"{task.Id} ({Short(task.Description)}) {Result(task)}")];
        }
    }

    /// <inheritdoc />
    public void Mute()
    {
        lock (gate)
        {
            foreach (BackgroundTask task in tasks.Values.Where(task => task.IsEnded))
            {
                task.IsMuted = true;
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
        => await End(true);

    /// <inheritdoc />
    public Task<IReadOnlyList<(string Id, string Description)>> Clear()
        => End(false);

    private async Task<IReadOnlyList<(string Id, string Description)>> End(bool isClosing)
    {
        IReadOnlyList<(string Id, string Description)> stopped = StopAll();
        List<Task> ending;

        lock (gate)
        {
            ending = [.. tasks.Values.Select(task => task.Completion.Task)];
        }

        await Task.WhenAny(Task.WhenAll(ending), Task.Delay(TimeSpan.FromSeconds(5), clock));
        List<IProcessGroup> remaining;

        lock (gate)
        {
            closed |= isClosing;
            remaining = [.. left.Where(group => group.IsRunning)];
            left.Clear();
        }

        foreach (IProcessGroup group in remaining)
        {
            group.End();
        }

        return stopped;
    }

    private BackgroundTask Register(string description)
    {
        lock (gate)
        {
            if (tasks.Values.Count(task => !task.IsEnded) >= limit)
            {
                throw new InvalidOperationException($"{limit} background tasks are running already; wait for some to finish or stop them.");
            }

            Prune();
            string id = $"task-{++counter}";
            BackgroundTask task = new(id, description, clock) { Number = counter, Origin = ToolCallScope.Origin };
            tasks[id] = task;
            return task;
        }
    }

    private void Forget(BackgroundTask task)
    {
        lock (gate)
        {
            tasks.Remove(task.Id);
        }
    }

    private async Task Run(BackgroundTask task, IShellCommand command, ShellOutput output, int seconds, IDisposable held)
    {
        using (held)
        using (command)
        {
            try
            {
                Task readers = shell.Read(command.Process, output, task.Live);
                task.OnCancel = command.Stop;
                using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(seconds), clock);
                using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, task.Source.Token);
                bool timedOut = false;

                try
                {
                    await command.Process.WaitForExitAsync(either.Token);
                    Keep(command.Group);
                }
                catch (OperationCanceledException)
                {
                    command.Stop();
                    timedOut = timeout.IsCancellationRequested && !task.IsStopped;
                }

                await Task.WhenAny(readers, Task.Delay(TimeSpan.FromSeconds(2), clock));
                if (task.IsStopped)
                {
                    End(task, "was stopped", PromptTaskOutcome.Stopped);
                }
                else if (timedOut)
                {
                    End(task, $"timed out and was stopped (limit {seconds} seconds)", PromptTaskOutcome.TimedOut);
                }
                else
                {
                    End(task, $"ended with exit code {command.Process.ExitCode}", PromptTaskOutcome.Finished, command.Process.ExitCode);
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or IOException)
            {
                command.Stop();
                output.Add(exception.Message);
                End(task, "failed", PromptTaskOutcome.Failed);
            }
        }
    }

    private async Task Run(BackgroundTask task, Func<CancellationToken, Task<string>> run)
    {
        try
        {
            string result = await Task.Run(() => Apart(task.Id, run, task.Source.Token), CancellationToken.None);
            task.Result = result;
            End(task, "finished", PromptTaskOutcome.Finished);
        }
        catch (OperationCanceledException)
        {
            End(task, "was stopped", PromptTaskOutcome.Stopped);
        }
        catch (Exception exception)
        {
            task.Result = exception.Message;
            End(task, "failed", PromptTaskOutcome.Failed);
        }
    }

    // The call that started it does not wait for it.
    private Task<string> Apart(string id, Func<CancellationToken, Task<string>> run, CancellationToken cancellation)
    {
        ToolCallScope.Leave(id);
        return run(cancellation);
    }

    // The handlers have run by the time a wait for the task returns, so that a session tells of the end before it is disposed of.
    private void End(BackgroundTask task, string said, PromptTaskOutcome outcome, int? exitCode = null)
    {
        if (!task.Finish(said))
        {
            return;
        }

        try
        {
            task.Live?.Dispose();
            Ended?.Invoke(new PromptTaskEvent { Id = task.Id, CallId = task.Origin?.CallId, Description = task.Description, IsHelper = task.IsHelper, Outcome = outcome, ExitCode = exitCode });
        }
        finally
        {
            task.Completion.TrySetResult();
        }
    }

    private string Result(BackgroundTask task)
    {
        string body = task.Output is { } output ? output.Tail(reportLines) : task.Result ?? string.Empty;
        string cut = task.Output is { IsCut: true } ? " The middle of its output was not kept." : string.Empty;
        return $"{task.Outcome} after {Span(task.Elapsed)}.{cut}{(body.Length == 0 ? string.Empty : $"\n{body}")}";
    }

    private string Short(string description)
    {
        string line = description.ReplaceLineEndings(" ");
        return line[..Math.Min(80, line.Length)];
    }

    private List<BackgroundTask> Select(IReadOnlyList<string>? ids)
    {
        lock (gate)
        {
            if (ids is not { Count: > 0 })
            {
                return [.. tasks.Values.Where(task => !task.IsReported || !task.IsEnded)];
            }

            return [.. ids.Select(id => tasks.TryGetValue(id.Trim(), out BackgroundTask? found) ? found : throw Unknown(id))];
        }
    }

    private BackgroundTask Find(string id)
    {
        lock (gate)
        {
            return tasks.TryGetValue(id.Trim(), out BackgroundTask? found) ? found : throw Unknown(id);
        }
    }

    private void Prune()
    {
        List<BackgroundTask> ended = [.. tasks.Values.Where(task => task.IsEnded && (task.IsReported || task.IsStopped)).OrderBy(task => task.Number)];

        foreach (BackgroundTask old in ended.Take(Math.Max(0, ended.Count - keepEnded)))
        {
            tasks.Remove(old.Id);
            old.Release();
        }
    }

    private InvalidOperationException Unknown(string id)
        => id.Trim().StartsWith("task-", StringComparison.Ordinal) && int.TryParse(id.Trim()[5..], NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number >= 1 && number <= counter
            ? new InvalidOperationException($"{id.Trim()} ended and was cleared: only the {keepEnded} latest ended tasks are kept once they have been reported or stopped.")
            : new InvalidOperationException($"There is no task {id}.");

    private string Follow()
        => "Use task_wait with a timeout to hear when it ends while you keep writing status updates, task_output to read what it wrote and task_stop to end it. Wait for every task to end before you reply.";

    private string Report(List<BackgroundTask> watched)
    {
        List<string> parts = [];

        foreach (BackgroundTask task in watched.Where(task => task.IsEnded && !task.IsReported))
        {
            task.IsReported = true;
            parts.Add($"{task.Id} {Result(task)}");
        }

        bool timedOut = parts.Count == 0;

        foreach (BackgroundTask task in watched.Where(task => !task.IsEnded))
        {
            string last = task.Output is { } output ? output.Tail(tailLines) : string.Empty;
            parts.Add($"{task.Id} is still running after {Span(task.Elapsed)} ({Short(task.Description)}).{(last.Length == 0 ? string.Empty : $" Latest output:\n{last}")}");
        }

        string report = parts.Count == 0 ? "Nothing new: every task you asked about was already reported." : string.Join("\n\n", parts);
        return timedOut && parts.Count > 0 ? $"{report}\n\nThe time was up and no task has ended. If you owe the user a status update, write it now as a normal message (what you have done and what comes next) before you wait again." : report;
    }

    private string Span(TimeSpan time)
        => time.TotalMinutes >= 1 ? $"{(int)time.TotalMinutes} min {time.Seconds} s" : $"{Math.Max(1, (int)time.TotalSeconds)} s";

    private sealed class BackgroundTask(string id, string description, TimeProvider clock)
    {
        private readonly DateTimeOffset started = clock.GetUtcNow();

        private readonly object sync = new();

        private DateTimeOffset? ended;

        public string Id { get; } = id;

        public int Number { get; init; }

        public ToolOrigin? Origin { get; init; }

        public string Description { get; } = description;

        public ShellOutput? Output { get; set; }

        public ILiveOutput? Live { get; set; }

        public string? Result { get; set; }

        public string Outcome { get; private set; } = string.Empty;

        public bool IsStopped { get; set; }

        public bool IsReported { get; set; }

        public bool IsMuted { get; set; }

        public bool IsHelper { get; set; }

        // It counts as ended from before it is told of, so that whoever is told finds it so. Completion is only for waiting until it was told.
        public bool IsEnded => Ended is not null;

        public Action? OnCancel { get; set; }

        public CancellationTokenSource Source { get; } = new();

        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TimeSpan Elapsed => (Ended ?? clock.GetUtcNow()) - started;

        private DateTimeOffset? Ended
        {
            get
            {
                lock (sync)
                {
                    return ended;
                }
            }
        }

        public void Release()
            => Source.Dispose();

        public void Cancel()
        {
            Source.Cancel();
            OnCancel?.Invoke();
        }

        // The completion is set by the caller, once the end was told of.
        public bool Finish(string outcome)
        {
            lock (sync)
            {
                if (ended is not null)
                {
                    return false;
                }

                Outcome = outcome;
                ended = clock.GetUtcNow();
                return true;
            }
        }
    }
}
