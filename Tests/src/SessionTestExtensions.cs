namespace Markwardt.LiveAi.Tests;

internal static class SessionTestExtensions
{
    extension(IPromptSession session)
    {
        public async Task<List<string>> Messages(string input, PromptRequestOptions? options = null, CancellationToken cancellation = default)
            => [.. (await session.EventList(input, options, cancellation)).OfType<PromptMessageEvent>().Select(message => message.Text)];

        /// <summary>
        /// Gives the events the tool reported for a prompt, and throws when it fails.
        /// </summary>
        public async Task<List<PromptEvent>> EventList(string input, PromptRequestOptions? options = null, CancellationToken cancellation = default)
        {
            PromptWork work = Assert.IsType<PromptWork>(session.Start(input, options));
            using CancellationTokenRegistration cancelling = cancellation.Register(work.Cancel);
            await work.Answer(cancellation);
            return [.. (await work.Events().ToListAsync()).Where(happened => happened is not PromptModelEvent).Select(happened => happened with { Work = null })];
        }
    }
}
