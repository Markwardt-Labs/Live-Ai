namespace Markwardt.LiveAi.Tests.Unit;

public sealed class TurnTrackerTests
{
    private readonly TurnTracker turn = new();

    private void Run(string? id = "prompt", bool takesInput = true)
    {
        turn.Begin();
        turn.Send(id, takesInput);
        turn.Start(id);
    }

    [Fact]
    public void AnInterrupt_BeforeAnythingWasSent_HasNothingToStop()
    {
        Assert.Equal(TurnInterrupt.Nothing, turn.Interrupt());
        turn.Begin();

        Assert.Equal((TurnInterrupt.Nothing, TurnState.Idle), (turn.Interrupt(), turn.State));
    }

    [Fact]
    public void AnInterrupt_WhileTheWorkIsSent_IsPassedOnWhenTheToolHasTakenIt()
    {
        turn.Begin();
        turn.Send("prompt");

        Assert.Equal((TurnInterrupt.Later, TurnState.Sending), (turn.Interrupt(), turn.State));
        Assert.True(turn.Start("prompt"));
        Assert.Equal((TurnInterrupt.Now, TurnState.Interrupted), (turn.Interrupt(), turn.State));
    }

    [Fact]
    public void AnInterrupt_IsNotCarriedIntoTheNextWork()
    {
        turn.Begin();
        turn.Send("first");
        turn.Interrupt();
        turn.End();
        turn.Begin();
        turn.Send("second");

        Assert.False(turn.Start("second"));
        Assert.Equal(TurnState.Running, turn.State);
    }

    [Fact]
    public void AnInterrupt_AfterTheEnd_HasNothingToStop()
    {
        Run();
        turn.Complete();

        Assert.Equal((TurnInterrupt.Nothing, TurnState.Done), (turn.Interrupt(), turn.State));
    }

    [Fact]
    public async Task Add_IsOnlyTakenByRunningWorkThatTakesInput()
    {
        Assert.Null(await turn.Add("a"));
        turn.Begin();
        turn.Send("prompt");
        turn.Start("prompt");
        Assert.NotNull(await turn.Add("a"));
        turn.Interrupt();
        Assert.Null(await turn.Add("b"));

        Run(takesInput: false);
        Assert.Null(await turn.Add("c"));

        Run();
        turn.Complete();
        Assert.Null(await turn.Add("d"));
    }

    [Fact]
    public async Task Add_ForWorkThatIsOver_DoesNotJoinTheNext()
    {
        turn.Begin();
        turn.Send("first");
        Task<TurnInput?> waiting = turn.Add("a", work: "first");
        turn.End();
        Assert.Null(await waiting);

        Run("second");

        Assert.Null(await turn.Add("b", work: "first"));
        Assert.NotNull(await turn.Add("c", work: "second"));
        Assert.NotNull(await turn.Add("d"));
    }

    [Theory]
    [InlineData("taken")]
    [InlineData("interrupted")]
    [InlineData("failed")]
    public async Task Add_WhileTheWorkIsSent_WaitsForTheToolToTakeIt(string outcome)
    {
        turn.Begin();
        turn.Send("prompt");
        Task<TurnInput?> adding = turn.Add("a");
        Assert.False(adding.IsCompleted);

        if (outcome == "failed")
        {
            turn.End();
        }
        else
        {
            _ = outcome == "interrupted" ? turn.Interrupt() : TurnInterrupt.Nothing;
            turn.Start("prompt");
        }

        Assert.Equal(outcome == "taken", await adding is not null);
    }

    [Fact]
    public async Task Complete_WithInputThatIsNotRecorded_GoesOnOnlyWhenItAwaitsInput()
    {
        Run();
        await turn.Add("a", "a");

        Assert.False(turn.Complete(true));
        Assert.Equal(TurnState.Running, turn.State);
        Assert.Equal("prompt", turn.Record("prompt"));
        Assert.Equal("a", turn.Record("a"));
        Assert.True(turn.Complete(true));

        Run();
        await turn.Add("b", "b");
        Assert.True(turn.Complete());
        Assert.NotEmpty(turn.Waiting);
    }

    [Fact]
    public async Task Complete_OfInterruptedWork_AwaitsInputOnlyWhenItWasNotTakenBack()
    {
        Run();
        await turn.Add("a", "a");
        turn.Interrupt();

        Assert.False(turn.Complete(true));
        Assert.True(turn.Complete(true, false));
    }

    [Fact]
    public async Task Complete_AndInputAtTheSameTime_NeverLeaveInputBehind()
    {
        for (int round = 0; round < 2000; round++)
        {
            Run();
            using Barrier barrier = new(2);
            Task<TurnInput?> adding = Task.Run(() =>
            {
                barrier.SignalAndWait();
                return turn.Add("a");
            });
            barrier.SignalAndWait();
            bool over = turn.Complete(true);

            Assert.Equal(over, await adding is null);
            turn.End();
        }
    }

    [Fact]
    public async Task Record_WithoutAName_IsOfTheOldest()
    {
        Run();
        await turn.Add("a", "a");
        await turn.Add("b", "b");

        Assert.Equal(("prompt", "a", "b", null), (turn.Record(null), turn.Record(null), turn.Record(null), turn.Record(null)));
        Assert.Empty(turn.Waiting);
    }

    [Fact]
    public async Task Record_OfWhatIsNotKnown_ReportsNothingAndLeavesTheRest()
    {
        Run();
        await turn.Add("a", "a");

        Assert.Null(turn.Record("other"));
        Assert.True(turn.IsPromptUnread);
        Assert.NotEmpty(turn.Waiting);
    }

    [Fact]
    public void IsPromptUnread_IsOnlyKnownOfAPromptTheToolNamed()
    {
        turn.Begin();
        turn.Send("prompt");
        turn.Start();
        Assert.False(turn.IsPromptUnread);

        turn.Begin();
        turn.Send("prompt");
        turn.Start("message-1");
        Assert.True(turn.IsPromptUnread);
        Assert.Equal("prompt", turn.Record("message-1"));
        Assert.False(turn.IsPromptUnread);
    }

    [Fact]
    public async Task Answer_TellsWhetherTheToolAcceptedTheInput()
    {
        Run();
        TurnInput accepted = (await turn.Add("a"))!;
        TurnInput refused = (await turn.Add("b"))!;
        TurnInput recorded = (await turn.Add("c", "c"))!;

        turn.Accept(accepted, "message-a");
        turn.Drop(refused);
        turn.Record("c");

        Assert.True(await accepted.Answer);
        Assert.False(await refused.Answer);
        Assert.True(await recorded.Answer);
        Assert.Equal("a", turn.Record("message-a"));
        Assert.Empty(turn.Waiting);
    }

    [Fact]
    public async Task Answer_WhenTheWorkEndsFirst_IsNo()
    {
        Run();
        TurnInput input = (await turn.Add("a"))!;
        turn.Complete();
        Assert.False(input.Answer.IsCompleted);

        turn.End();

        Assert.False(await input.Answer);
    }

    [Fact]
    public async Task Settle_WaitsForTheAnswersAndTellsWhatIsRecordedAndWhatIsHeld()
    {
        Run();
        TurnInput early = (await turn.Add("a"))!;
        TurnInput held = (await turn.Add("b"))!;
        TurnInput refused = (await turn.Add("c"))!;
        Assert.Null(turn.Record("message-a"));

        Task<(IReadOnlyList<string> Recorded, IReadOnlyList<string> Held)> settling = turn.Settle();
        Assert.Null(await turn.Add("d"));
        turn.Accept(early, "message-a");
        turn.Accept(held, "message-b");
        Assert.False(settling.IsCompleted);
        turn.Drop(refused);
        (IReadOnlyList<string> recorded, IReadOnlyList<string> left) = await settling;

        Assert.Equal(["a"], recorded);
        Assert.Equal(["message-b"], left);
        Assert.Equal([held], turn.Waiting);
        Assert.Equal(TurnState.Running, turn.State);
        Assert.Equal("b", turn.Record("message-b"));
        Assert.Empty((await turn.Settle()).Held);
    }

    [Fact]
    public async Task AnswersToInputOfEarlierWork_ChangeNothing()
    {
        Run();
        TurnInput late = (await turn.Add("a"))!;
        turn.Complete();
        turn.End();
        Run();

        turn.Accept(late, "message-a");

        Assert.Null(turn.Record("message-a"));
        Assert.Empty(turn.Waiting);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void End_LeavesTheProcessUsableOnlyAfterWorkThatWasCompleted(bool completed)
    {
        Assert.True(turn.IsReusable);
        Run();

        if (completed)
        {
            turn.Complete();
        }

        turn.End();
        turn.Begin();

        Assert.Equal(completed, turn.IsReusable);
    }

    [Fact]
    public async Task Complete_DoesNotWaitForDiscardableInput()
    {
        turn.Begin();
        turn.Send("prompt");
        turn.Start();
        TurnInput? note = await turn.Add("note", isDiscardable: true);

        Assert.True(turn.Complete(true));
        Assert.Equal(note, Assert.Single(turn.Waiting));
    }
}
