namespace Markwardt.LiveAi.Tests.Unit;

public sealed class PromptSignInTests
{
    private readonly ManualTime time = new();

    private readonly Mock<ISignInFlow> flow = new();

    public PromptSignInTests()
    {
        flow.Setup(given => given.Lifetime).Returns(TimeSpan.FromMinutes(5));
        flow.Setup(given => given.Wait(It.IsAny<CancellationToken>())).Returns((CancellationToken token) => Task.Delay(Timeout.Infinite, token));
    }

    private PromptSignIn Subject(PromptAccount? account = null)
        => new(flow.Object, _ => Task.FromResult(account), null, time);

    [Fact]
    public async Task ASignInNobodyFinishes_Expires()
    {
        await using PromptSignIn signIn = Subject();
        Assert.Equal(time.GetUtcNow() + TimeSpan.FromMinutes(5), signIn.ExpiresAt);

        time.Advance(TimeSpan.FromMinutes(5));

        PromptException exception = await Assert.ThrowsAsync<PromptException>(() => signIn.Completion.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Equal("sign_in_expired", exception.Failure.Code);
        Assert.Equal(PromptSignInState.Expired, signIn.State);
        flow.Verify(given => given.DisposeAsync(), Times.Once);
    }

    [Fact]
    public async Task ASignInThatEndsWithoutAnAccount_Fails()
    {
        flow.Setup(given => given.Wait(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        await using PromptSignIn signIn = Subject();

        Assert.Equal("sign_in_failed", (await Assert.ThrowsAsync<PromptException>(() => signIn.Completion)).Failure.Code);
    }

    [Fact]
    public async Task ACompletedSignIn_StaysCompletedWhenItIsCanceled()
    {
        flow.Setup(given => given.Wait(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        await using PromptSignIn signIn = Subject(new PromptAccount { Name = "someone" });
        Assert.Equal("someone", (await signIn.Completion).Name);

        await signIn.Cancel();

        Assert.Equal(PromptSignInState.Completed, signIn.State);
    }

    [Fact]
    public async Task ACodeWhoseDeliveryIsCanceled_CanBeEnteredAgain()
    {
        flow.Setup(given => given.NeedsCode).Returns(true);
        flow.Setup(given => given.Wait(It.IsAny<CancellationToken>())).Returns((CancellationToken token) => Task.Delay(Timeout.Infinite, token));
        flow.Setup(given => given.Enter("code", It.IsAny<CancellationToken>())).Returns((string _, CancellationToken token) => Task.Delay(Timeout.Infinite, token));
        await using PromptSignIn signIn = Subject();
        using CancellationTokenSource source = new();
        Task entering = signIn.Enter("code", source.Token);
        Assert.Equal(PromptSignInState.Checking, signIn.State);

        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => entering);
        Assert.Equal(PromptSignInState.Waiting, signIn.State);
    }

    [Fact]
    public async Task ASignInThatTakesNoCode_RefusesOne()
    {
        await using PromptSignIn signIn = Subject();

        await PromptAssert.Fails(PromptFailureKind.WrongState, () => signIn.Enter("code"));
        await Assert.ThrowsAsync<ArgumentException>(() => signIn.Enter(" "));
    }
}
