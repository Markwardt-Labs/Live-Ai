namespace Markwardt.LiveAi.Tests;

/// <summary>
/// The fake prompter, whose sessions answer by the markers.
/// </summary>
internal sealed class FakeSessionHarness : SessionHarness
{
    private readonly ConcurrentQueue<FakePrompt> asked = new();

    private readonly ConcurrentDictionary<string, string> answers = new();

    private volatile bool isBusy;

    private volatile bool isReleased;

    private int ended;

    private int works;

    public FakeSessionHarness(TimeProvider? time = null)
        => Prompter = new FakePrompter { Time = time, OnCreate = Prepare };

    public override IPrompter Prompter { get; }

    public override bool IsBusy => isBusy;

    public override void Release()
        => isReleased = true;

    public override void Reset()
        => isBusy = isReleased = false;

    public override string Told()
        => string.Join('\n', asked.SelectMany(prompt => (string[])[.. prompt.Notes, prompt.Text, .. prompt.SteeredNotes, .. prompt.Steered]));

    public override Task Answer(string marker, string answer)
    {
        answers[marker] = answer;
        Release();
        return Task.CompletedTask;
    }

    public override Task EndTask(IPromptSession session)
    {
        ((FakePromptSession)session).EndTask(new PromptTaskEvent { Id = $"task-{++ended}", Description = "echo mk-done-task", Outcome = PromptTaskOutcome.Finished, ExitCode = 0 });
        return Task.CompletedTask;
    }

    public override int Works()
        => works;

    // It has no process that could be released.
    public override Task Released()
        => Task.CompletedTask;

    private void Prepare(FakePromptSession session)
    {
        session.AnswerWith(Work);
        session.Watch(happened =>
        {
            if (happened is PromptStateEvent { State: PromptSessionState.Working })
            {
                Interlocked.Increment(ref works);
            }
        });
    }

    private async IAsyncEnumerable<PromptEvent> Work(FakePrompt prompt, [EnumeratorCancellation] CancellationToken cancellation)
    {
        asked.Enqueue(prompt);
        await Task.Yield();
        string marker = Marker(prompt.Text);

        if (marker.StartsWith("mk-fail-", StringComparison.Ordinal))
        {
            throw new PromptException("the model failed");
        }

        if (marker.StartsWith("mk-part-", StringComparison.Ordinal))
        {
            yield return new PromptDeltaEvent { Text = "part:" };
            yield return new PromptDeltaEvent { Text = marker };
            isBusy = true;
            await Task.Delay(Timeout.Infinite, cancellation);
        }

        if (marker.StartsWith("mk-hold-", StringComparison.Ordinal) || marker.StartsWith("mk-work-", StringComparison.Ordinal))
        {
            bool isAdding = marker.StartsWith("mk-hold-", StringComparison.Ordinal);
            isBusy = true;

            while (!isReleased || (isAdding && prompt.Steered.Count == 0))
            {
                await Task.Delay(5, cancellation);
            }

            marker = isAdding ? Marker(prompt.Steered[^1]) : marker;
        }

        yield return new PromptMessageEvent
        {
            Text = answers.TryGetValue(marker, out string? answer) ? answer : marker.Split('-')[1] switch
            {
                "json" => $$"""{"word":"{{marker}}"}""",
                "wrong" => """{"word":1}""",
                _ => $"re:{marker}"
            }
        };
    }

    private string Marker(string text)
        => Regex.Matches(text, "mk-[a-z]+-[a-z]+")[^1].Value;
}
