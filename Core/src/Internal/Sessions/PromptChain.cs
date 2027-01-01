namespace Markwardt.LiveAi;

/// <summary>
/// Reads the conversation of a session over all its segments, and tells the handovers in the conversations apart from what was said.
/// </summary>
internal interface IPromptChain
{
    /// <summary>
    /// Reads the entries of one segment, newest first, without the handovers.
    /// </summary>
    /// <param name="engine">The tool of the segment.</param>
    /// <param name="segment">The segment.</param>
    /// <param name="part">The place of the segment in the session, which the points of the entries carry.</param>
    /// <param name="moved">Whether the session was ever moved; a conversation of one that was not is passed through as it is read.</param>
    /// <param name="before">The point whose entry and all newer ones are left out, or <see langword="null" /> to read from the newest.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The entries.</returns>
    IAsyncEnumerable<PromptHistoryEntry> Read(IPromptEngine engine, PromptSegment segment, int part, bool moved, PromptHistoryPoint? before = null, CancellationToken cancellation = default);
}

/// <inheritdoc />
internal sealed class PromptChain : IPromptChain
{
    private readonly Regex handover = new(@"<session-handover id=""([0-9a-f]+)"">.*?</session-handover>\s*", RegexOptions.Singleline | RegexOptions.CultureInvariant);

    /// <inheritdoc />
    public async IAsyncEnumerable<PromptHistoryEntry> Read(IPromptEngine engine, PromptSegment segment, int part, bool moved, PromptHistoryPoint? before = null, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        if (segment.Conversation is not { } conversation)
        {
            yield break;
        }

        if (!moved)
        {
            await foreach (PromptHistoryEntry entry in engine.ReadHistory(conversation, before is { } place ? place with { Part = 0 } : null, cancellation))
            {
                yield return entry with { Point = entry.Point with { Part = part } };
            }

            yield break;
        }

        // The whole record of the point, as it can be the one the handover is in.
        IAsyncEnumerable<PromptHistoryEntry> entries = engine.ReadHistory(conversation, before is { } point ? new PromptHistoryPoint(point.Position, int.MaxValue) : null, cancellation);

        // Newest first, so which segment entries belong to shows at the handover that began it, which comes after them.
        List<PromptHistoryEntry> group = [];
        (string Id, long Position)? began = null;

        await foreach (PromptHistoryEntry read in entries)
        {
            PromptHistoryEntry entry = read with { Point = read.Point with { Part = part } };

            // The rest of the record the handover is in, such as its notes, belongs to it.
            if (began is { } ended && entry.Point.Position != ended.Position)
            {
                if (ended.Id == segment.Handover)
                {
                    foreach (PromptHistoryEntry kept in group.Where(kept => kept.Point.IsBefore(before)))
                    {
                        yield return kept;
                    }

                    yield break;
                }

                group.Clear();
                began = null;
            }

            if (entry.Event is PromptInputEvent input && handover.Match(input.Text) is { Success: true } found)
            {
                began = (found.Groups[1].Value, entry.Point.Position);
                string said = handover.Replace(input.Text, string.Empty);

                if (said.Length > 0)
                {
                    group.Add(entry with { Event = input with { Text = said } });
                }
            }
            else
            {
                group.Add(entry);
            }
        }

        // What is older than every handover belongs to the segment the conversation was made for.
        if (began is { } last ? last.Id == segment.Handover : segment.Handover is null)
        {
            foreach (PromptHistoryEntry kept in group.Where(kept => kept.Point.IsBefore(before)))
            {
                yield return kept;
            }
        }
    }
}
