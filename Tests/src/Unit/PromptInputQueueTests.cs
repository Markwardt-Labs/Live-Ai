namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptInputQueueTests
{
    private readonly PromptAnswers answers = new();

    private readonly Mock<IPromptProcess> process = new();

    private readonly Mock<IPromptEngine> engine = new();

    private readonly ConcurrentQueue<PromptSessionState> states = new();

    private readonly Channel<(PromptRun Run, TaskCompletionSource<Exception?> End)> works = Channel.CreateUnbounded<(PromptRun Run, TaskCompletionSource<Exception?> End)>();

    private readonly PromptInputQueue queue;

    private PromptQueuedInput? followUp;

    public PromptInputQueueTests()
        => queue = new PromptInputQueue(answers, states.Enqueue, _ => { }, () => Interlocked.Exchange(ref followUp, null), Work);

    private Task<Exception?> Work(PromptRun run)
    {
        TaskCompletionSource<Exception?> end = new(TaskCreationOptions.RunContinuationsAsynchronously);
        works.Writer.TryWrite((run, end));
        return end.Task;
    }

    private async Task<(PromptRun Run, TaskCompletionSource<Exception?> End)> Next()
        => await works.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

    private PromptQueuedInput Input(string text, params string[] notes)
        => new(text, [], null, notes);

    private PromptInput Prompt(string text, IReadOnlyList<string>? notes = null)
        => new() { Id = "prompt", Text = text, Model = "sonnet", Notes = notes ?? [] };

    private void Steers(Func<PromptInput, Task<bool>> steer)
        => process.Setup(mock => mock.Steer(It.IsAny<PromptInput>(), It.IsAny<CancellationToken>())).Returns((PromptInput input, CancellationToken _) => steer(input));

    private async Task Stop()
    {
        queue.Close();
        await queue.Finish();
    }

    [Fact]
    public async Task Input_WhileNothingRuns_StartsWorkAndWhatComesMeanwhileIsTheNextWork()
    {
        await queue.Deliver(Input("one"));
        (PromptRun first, TaskCompletionSource<Exception?> end) = await Next();
        await queue.Deliver(Input("two"));
        await queue.Deliver(Input("three"));
        end.SetResult(null);
        (PromptRun second, TaskCompletionSource<Exception?> last) = await Next();
        last.SetResult(null);
        await Stop();

        Assert.Equal(("one", "two\n\nthree"), (first.Text, second.Text));
        Assert.Equal([PromptSessionState.Working, PromptSessionState.Waiting], states);
    }

    [Fact]
    public async Task InputDuringARequest_RunsAfterItWithItsNotesButARequestIsRefused()
    {
        queue.BeginRequest(["first"], () => { });
        await queue.Deliver(Input("user", "later"));
        await Assert.ThrowsAsync<PromptException>(() => queue.Deliver(new PromptQueuedInput("mixed", [], "id", [])));
        Assert.Throws<PromptException>(() => queue.BeginRequest([], () => { }));
        Assert.Equal(["first"], queue.TakeNotes());
        queue.NotesArrived();

        queue.EndRequest();
        (PromptRun run, TaskCompletionSource<Exception?> end) = await Next();
        Assert.Equal(["later"], queue.TakeNotes());
        end.SetResult(null);
        await Stop();

        Assert.Equal("user", run.Text);
        Assert.Equal([PromptSessionState.Responding, PromptSessionState.Waiting, PromptSessionState.Working, PromptSessionState.Waiting], states);
    }

    [Fact]
    public async Task End_LetsWhatWaitsRunAndTakesNoMoreInput()
    {
        queue.BeginRequest([], () => { });
        await queue.Deliver(Input("before"));

        Task ending = queue.End();
        await PromptAssert.Fails(PromptFailureKind.Disposed, () => queue.Deliver(Input("after")));
        PromptAssert.Refuses(PromptFailureKind.Disposed, () => queue.BeginRequest([], () => { }));
        queue.EndRequest();
        (PromptRun run, TaskCompletionSource<Exception?> end) = await Next();
        Assert.False(ending.IsCompleted);
        end.SetResult(null);
        await ending.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("before", run.Text);
        Assert.Equal(PromptSessionState.Waiting, queue.State);
    }

    [Fact]
    public void ARequestThatCannotBeAsked_LeavesNeitherAStateNorItsNotes()
    {
        Assert.Throws<ArgumentException>(() => queue.BeginRequest(["note"], () => throw new ArgumentException("bad")));

        Assert.Equal(PromptSessionState.Waiting, queue.State);
        Assert.Empty(queue.TakeNotes());
    }

    [Fact]
    public async Task InputGivenToTheProcess_WaitsAgainAheadOfLaterInputUnlessItWasRecorded()
    {
        List<PromptInput> given = [];
        Steers(input =>
        {
            given.Add(input);
            return Task.FromResult(true);
        });
        await queue.Deliver(Input("one"));
        (_, TaskCompletionSource<Exception?> end) = await Next();
        queue.Attach(process.Object, engine.Object, Prompt("one"));
        await queue.Deliver(Input("read"));
        await queue.Deliver(Input("lost", "note"));
        queue.Recorded(given[0].Id!);
        queue.Detach();
        await queue.Deliver(Input("later"));

        queue.EndWork();
        end.SetResult(null);
        (PromptRun next, TaskCompletionSource<Exception?> last) = await Next();

        Assert.Equal("lost\n\nlater", next.Text);
        Assert.Equal(["note"], queue.TakeNotes());
        last.SetResult(null);
        await Stop();
    }

    [Fact]
    public async Task InputTheProcessFailsToTake_IsTheCallersToGiveAgainAndItsNotesWait()
    {
        Steers(_ => throw new IOException("gone"));
        await queue.Deliver(Input("one"));
        (_, TaskCompletionSource<Exception?> end) = await Next();
        queue.Attach(process.Object, engine.Object, Prompt("one"));

        await Assert.ThrowsAsync<IOException>(() => queue.Deliver(Input("two", "note")));

        Assert.Equal(["note"], queue.TakeNotes());
        queue.EndWork();
        end.SetResult(null);
        await Stop();
        Assert.False(works.Reader.TryRead(out _));
    }

    [Fact]
    public async Task InputWhoseWorkEndsWhileItIsGiven_RunsOnce()
    {
        TaskCompletionSource<bool> steering = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Steers(_ => steering.Task);
        await queue.Deliver(Input("one"));
        (_, TaskCompletionSource<Exception?> end) = await Next();
        queue.Attach(process.Object, engine.Object, Prompt("one"));
        Task delivering = queue.Deliver(Input("two"));
        queue.Detach();
        queue.EndWork();

        steering.SetResult(false);
        await delivering;
        end.SetResult(null);
        (PromptRun next, TaskCompletionSource<Exception?> last) = await Next();
        last.SetResult(null);
        await Stop();

        Assert.Equal("two", next.Text);
        Assert.False(works.Reader.TryRead(out _));
    }

    [Fact]
    public async Task Attach_JoinsWhatArrivedSinceTheWorkStartedAndTellsEachNoteOnce()
    {
        await queue.Deliver(Input("one", "a"));
        (_, TaskCompletionSource<Exception?> end) = await Next();
        await queue.Deliver(Input("two", "b"));
        IReadOnlyList<string> taken = queue.TakeNotes();
        await queue.Deliver(Input("three", "c"));

        PromptInput joined = queue.Attach(process.Object, engine.Object, Prompt("one", taken));

        Assert.Equal("one\n\ntwo\n\nthree", joined.Text);
        Assert.Equal(["a", "b", "c"], joined.Notes);
        queue.NotesArrived();
        queue.Recorded("prompt");
        queue.EndWork();
        Assert.Empty(queue.TakeNotes());
        end.SetResult(null);
        await Stop();
    }

    [Fact]
    public void NotesThatDidNotArrive_WaitAgainBeforeLaterOnes()
    {
        queue.BeginRequest(["first"], () => { });
        queue.TakeNotes();
        queue.EndWork();
        queue.EndRequest();
        queue.BeginRequest(["second"], () => { });

        Assert.Equal(["first", "second"], queue.TakeNotes());
    }

    [Fact]
    public async Task ARequestMixedIntoWorkThatEndsWithoutAnAnswer_Fails()
    {
        PromptPendingAnswer asked = answers.Ask("ok?", null);
        await queue.Deliver(new PromptQueuedInput(asked.Text, [], asked.Id, []));
        (_, TaskCompletionSource<Exception?> end) = await Next();

        end.SetResult(new IOException("broken"));

        await Assert.ThrowsAsync<IOException>(() => asked.Answer);
        await Stop();
    }

    [Fact]
    public async Task FollowUp_StartsWorkOnlyWhileNothingRuns()
    {
        followUp = Input("a task ended");
        queue.FollowUp();
        (PromptRun run, TaskCompletionSource<Exception?> end) = await Next();
        followUp = Input("another ended");
        queue.FollowUp();
        Assert.NotNull(followUp);

        end.SetResult(null);
        (PromptRun next, TaskCompletionSource<Exception?> last) = await Next();
        last.SetResult(null);
        await Stop();

        Assert.Equal(("a task ended", "another ended"), (run.Text, next.Text));
    }

    [Fact]
    public async Task QueuedRequests_TakeTurnsWithInputInTheOrderTheyCame()
    {
        await queue.Deliver(Input("one"));
        (_, TaskCompletionSource<Exception?> end) = await Next();
        Task first = queue.QueueRequest(["first"], () => { });
        await queue.Deliver(Input("two"));
        Task second = queue.QueueRequest([], () => { });
        PromptInput joined = queue.Attach(process.Object, engine.Object, Prompt("one"));
        queue.Detach();
        Assert.Equal("one\n\ntwo", joined.Text);
        queue.Recorded("prompt");
        queue.EndWork();
        await queue.Deliver(Input("three"));

        end.SetResult(null);
        await first.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(PromptSessionState.Responding, queue.State);
        Assert.Equal(["first"], queue.TakeNotes());
        Assert.False(second.IsCompleted);
        queue.EndRequest();
        await second.WaitAsync(TimeSpan.FromSeconds(10));
        queue.EndRequest();
        (PromptRun last, end) = await Next();
        end.SetResult(null);
        await Stop();

        Assert.Equal("three", last.Text);
    }

    [Fact]
    public async Task AQueuedRequestThatIsCancelled_IsTakenOutWithItsNotes()
    {
        using CancellationTokenSource cancellation = new();
        queue.BeginRequest([], () => { });
        Task dropped = queue.QueueRequest(["dropped"], () => { }, cancellation.Token);
        Task kept = queue.QueueRequest(["kept"], () => { });

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dropped);
        queue.EndRequest();
        await kept.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(["kept"], queue.TakeNotes());
        queue.EndRequest();
        Assert.Equal(PromptSessionState.Waiting, queue.State);
    }

    [Fact]
    public async Task InputWithAModel_IsWorkOfItsOwnAndRefusedWhileWorkRuns()
    {
        queue.BeginRequest([], () => { });
        await queue.Deliver(Input("one"));
        await queue.Deliver(Input("two") with { Effort = PromptEffort.Low });
        await queue.Deliver(Input("three"));
        queue.EndRequest();
        List<(string Text, PromptEffort? Effort)> runs = [];

        for (int work = 0; work < 3; work++)
        {
            (PromptRun run, TaskCompletionSource<Exception?> end) = await Next();
            Assert.Equal(run.Text, queue.Attach(process.Object, engine.Object, Prompt(run.Text)).Text);
            queue.Detach();
            runs.Add((run.Text, run.Effort?.Effort));
            await PromptAssert.Fails(PromptFailureKind.WrongState, () => queue.Deliver(Input("four") with { Effort = PromptEffort.Low }), "session_busy");
            end.SetResult(null);
        }

        await Stop();
        Assert.Equal([("one", null), ("two", PromptEffort.Low), ("three", null)], runs);
    }

    [Fact]
    public async Task Halt_DropsWhatWaitsAndKeepsWhatComesForTheResume()
    {
        await queue.Deliver(Input("one"));
        (_, TaskCompletionSource<Exception?> end) = await Next();
        await queue.Deliver(Input("dropped", "dropped"));
        Task request = queue.QueueRequest(["dropped"], () => { });

        queue.Halt();
        await PromptAssert.Fails(PromptFailureKind.Interrupted, () => request);
        await queue.Deliver(Input("later", "later"));
        queue.EndWork();
        end.SetResult(null);
        await queue.Idle().WaitAsync(TimeSpan.FromSeconds(10));
        await PromptAssert.Fails(PromptFailureKind.WrongState, () => Task.Run(() => queue.BeginRequest([], () => { })), "session_busy");
        queue.Resume();
        (PromptRun next, end) = await Next();

        Assert.Equal("later", next.Text);
        Assert.Equal(["later"], queue.TakeNotes());
        end.SetResult(null);
        await Stop();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Remind_NeverQueuesTheNoteAndSendsNoneWhileOneWaits(bool taken)
    {
        List<PromptInput> sent = [];
        engine.SetupGet(mock => mock.ReadsReminders).Returns(true);
        Steers(input =>
        {
            sent.Add(input);
            return Task.FromResult(taken);
        });
        await queue.Remind("nothing runs");
        await queue.Deliver(Input("one"));
        (PromptRun run, TaskCompletionSource<Exception?> end) = await Next();
        queue.Attach(process.Object, engine.Object, Prompt(run.Text));

        await queue.Remind("due");
        await queue.Remind("again");

        Assert.Equal(taken ? 1 : 2, sent.Count);
        queue.Recorded(sent[0].Id!);
        await queue.Remind("later");
        Assert.Equal(taken ? 2 : 3, sent.Count);
        Assert.All(sent, input => Assert.True(input.IsDiscardable));

        queue.Detach();
        queue.EndWork();
        end.SetResult(null);
        await queue.Idle().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(works.Reader.TryRead(out _));
        Assert.Empty(queue.TakeNotes());
        await Stop();
    }

    [Fact]
    public async Task Close_DropsWhatWaitsAndFailsTheRequestsWithoutAnAnswer()
    {
        await queue.Deliver(Input("one"));
        (_, TaskCompletionSource<Exception?> end) = await Next();
        PromptPendingAnswer asked = answers.Ask("ok?", null);
        await queue.Deliver(new PromptQueuedInput(asked.Text, [], asked.Id, []));
        queue.Close();

        await PromptAssert.Fails(PromptFailureKind.Disposed, () => queue.Deliver(Input("late")));
        end.SetResult(null);
        await queue.Finish();

        await PromptAssert.Fails(PromptFailureKind.Disposed, () => asked.Answer);
        Assert.False(works.Reader.TryRead(out _));
        Assert.Equal(PromptSessionState.Waiting, queue.State);
    }
}
