namespace Markwardt.LiveAi.Tests;

internal sealed class TranscriptTrace : IPromptTrace
{
    private readonly object gate = new();

    private readonly List<(bool Sent, string Message)> messages = [];

    public IReadOnlyList<(bool Sent, string Message)> Messages
    {
        get
        {
            lock (gate)
            {
                return [.. messages];
            }
        }
    }

    public void Sent(string message)
        => Add(true, message);

    public void Received(string message)
        => Add(false, message);

    private void Add(bool sent, string message)
    {
        lock (gate)
        {
            messages.Add((sent, message));
        }
    }
}
