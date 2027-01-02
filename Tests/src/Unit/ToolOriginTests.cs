namespace Markwardt.LiveAi.Tests.Unit;

public sealed class ToolOriginTests
{
    [Fact]
    public async Task ATaskThatACallStarted_IsToldWithTheCallAndItsWorkKnowsBoth()
    {
        await using PromptTasks tasks = new();
        TaskCompletionSource<PromptTaskEvent> ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        tasks.Ended += ended.SetResult;
        ToolOrigin? origin = null;

        await ToolCallScope.Run(null, () => Task.FromResult(tasks.StartHelper("look", _ =>
        {
            origin = ToolCallScope.Origin;
            return Task.FromResult("found");
        })), () => "call-7");
        PromptTaskEvent told = await ended.Task.WaitAsync(TimeSpan.FromMinutes(1));

        Assert.Equal(("task-1", "call-7"), (told.Id, told.CallId));
        Assert.Equal(("task-1", "call-7"), (origin?.TaskId, origin?.CallId));
    }
}
