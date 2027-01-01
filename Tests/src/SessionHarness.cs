namespace Markwardt.LiveAi.Tests;

/// <summary>
/// A prompter as the behaviour contract of sessions drives it: the fake one, or the real one over a stand-in. What the AI does with an input is said by the last marker in it, as for a <see cref="ProviderHarness" />: <c>mk-say-x</c> is answered <c>re:mk-say-x</c>, <c>mk-hold-x</c> keeps the AI busy until it is interrupted, or until input has been added and <see cref="Release" /> is called, when it answers that input, <c>mk-work-x</c> keeps it busy until <see cref="Release" /> alone, <c>mk-part-x</c> streams <c>part:mk-part-x</c> in two pieces and keeps the message open until it is interrupted, <c>mk-json-x</c> is answered <c>{"word":"mk-json-x"}</c>, <c>mk-wrong-x</c> with structured output that never fits, and <c>mk-fail-x</c> makes the model fail.
/// </summary>
internal abstract class SessionHarness : IAsyncDisposable
{
    protected SessionHarness()
        => Workspace = Directory.CreateDirectory(Temp.Combine("project")).FullName;

    public TempFolder Temp { get; } = new();

    public string Workspace { get; }

    public abstract IPrompter Prompter { get; }

    /// <summary>
    /// Gets a value indicating whether the AI has begun a prompt that keeps it busy.
    /// </summary>
    public abstract bool IsBusy { get; }

    /// <summary>
    /// Gets the folders the library and the tool keep what belongs to sessions in, which there are none of without files.
    /// </summary>
    public virtual IReadOnlyList<string> Kept { get; } = [];

    public PromptSetup Setup => new ClaudeSetup { WorkspacePath = Workspace, ApiKey = "key" };

    /// <summary>
    /// Gets a setup of another provider.
    /// </summary>
    public PromptSetup Other => new CodexSetup { WorkspacePath = Workspace, ApiKey = "key" };

    /// <summary>
    /// Gets a setup of another account of the provider of <see cref="Setup" />.
    /// </summary>
    public PromptSetup OtherAccount => new ClaudeSetup { WorkspacePath = Workspace, ApiKey = "key", Account = Directory.CreateDirectory(Temp.Combine("account")).FullName };

    /// <summary>
    /// Gets a setup of a server on this machine, which takes one prompt at a time unless the environment says otherwise.
    /// </summary>
    public PromptSetup Local => new LocalSetup { WorkspacePath = Workspace, Model = "model" };

    /// <summary>
    /// Lets the AI go on with what keeps it busy, and with everything after it until <see cref="Reset" />.
    /// </summary>
    public abstract void Release();

    /// <summary>
    /// Makes the AI ready to be kept busy again.
    /// </summary>
    public abstract void Reset();

    /// <summary>
    /// Reads everything the first provider's AI was told, notes included.
    /// </summary>
    public abstract string Told();

    /// <summary>
    /// Has the AI answer a mixed request that keeps it busy, or was added to work that does, and lets it go on.
    /// </summary>
    /// <param name="marker">The marker of the request.</param>
    /// <param name="answer">The answer: text, or an object as JSON.</param>
    public abstract Task Answer(string marker, string answer);

    /// <summary>
    /// Has a background task of the AI, <c>echo mk-done-task</c>, start and end by itself. The session has to allow the shell and have had a prompt.
    /// </summary>
    public abstract Task EndTask(IPromptSession session);

    /// <summary>
    /// Gets how often a session has begun to work, which a direct request does not count as.
    /// </summary>
    /// <returns>The number, of all sessions.</returns>
    public abstract int Works();

    /// <summary>
    /// Waits until the process of the AI's tool has ended, where there is one.
    /// </summary>
    public abstract Task Released();

    public virtual ValueTask DisposeAsync()
    {
        Temp.Dispose();
        return ValueTask.CompletedTask;
    }
}
