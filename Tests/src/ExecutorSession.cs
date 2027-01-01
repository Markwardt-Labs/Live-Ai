namespace Markwardt.LiveAi.Tests;

/// <summary>
/// A session whose requests run through the real request pipeline over a mocked executor, for testing the request pipeline without a whole session.
/// </summary>
internal sealed class ExecutorSession
{
    private readonly PromptRequester requester;

    public ExecutorSession(IPromptExecutor executor)
    {
        requester = new PromptRequester(executor);
        Mock<IPromptSession> mock = new();
        mock.Setup(session => session.Request(It.IsAny<string>(), It.IsAny<PromptRequestOptions?>(), It.IsAny<CancellationToken>())).Returns((string input, PromptRequestOptions? options, CancellationToken cancellation) => requester.Request(input, options ?? new(), cancellation));
        mock.Setup(session => session.Start(It.IsAny<string>(), It.IsAny<PromptRequestOptions?>())).Returns((string input, PromptRequestOptions? options) => requester.Start(input, options ?? new()));
        Session = mock.Object;
    }

    public IPromptSession Session { get; }
}
