namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptReportsTests
{
    [Fact]
    public async Task TheCallersOwnCancel_StaysACancelAlsoWhenTheSessionCloses()
    {
        CancellationToken cancelled = new(true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.FromCanceled(cancelled).Reported(cancelled, cancelled));
    }

    [Fact]
    public async Task ClosingTheSession_IsNotACancel()
    {
        CancellationToken closing = new(true);

        PromptException exception = await PromptAssert.Fails(PromptFailureKind.Disposed, () => Task.FromCanceled<int>(closing).Reported(closing));

        Assert.IsAssignableFrom<OperationCanceledException>(exception.InnerException);
    }

    [Fact]
    public void WhatTheToolSaidBeforeTheSessionClosed_IsKept()
    {
        PromptException limit = new(new PromptFailure { Kind = PromptFailureKind.UsageLimit, Message = "used up" });

        Assert.Same(limit, limit.Reported(true));
    }

    [Theory]
    [InlineData(typeof(IOException), PromptFailureKind.Unknown)]
    [InlineData(typeof(UnauthorizedAccessException), PromptFailureKind.Unknown)]
    [InlineData(typeof(NotSupportedException), PromptFailureKind.Unsupported)]
    public void AnErrorOfTheSystem_IsReportedWithItsMessage(Type type, PromptFailureKind kind)
    {
        Exception error = (Exception)Activator.CreateInstance(type, "no")!;

        PromptException exception = Assert.IsType<PromptException>(error.Reported());

        Assert.Equal((kind, "no", error), (exception.Failure.Kind, exception.Message, exception.InnerException));
    }

    [Fact]
    public void AWrongArgument_IsReportedAsItIs()
    {
        ArgumentException error = new("no");

        Assert.Same(error, error.Reported(true));
    }
}
