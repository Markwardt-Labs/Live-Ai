namespace Markwardt.LiveAi;

/// <summary>
/// The places a server has for prompts, which are given out in the order they were asked for. A prompt that lent its place while a tool of it waited has it back ahead of those that have not begun.
/// </summary>
internal interface IPromptPlaces
{
    /// <summary>
    /// Asks for a place.
    /// </summary>
    /// <param name="waits">Is told whenever the prompt has to wait for its place, with the number of prompts that wait and come before it.</param>
    /// <returns>The place, which the prompt has once <see cref="IPromptPlace.Ready" /> completes. Dispose it when the prompt is over, or no longer wants it.</returns>
    IPromptPlace Enter(Action<int> waits);
}

/// <inheritdoc />
/// <param name="limit">Gives how many prompts run at once, without waiting for anything.</param>
internal sealed class PromptPlaces(Func<int> limit) : IPromptPlaces
{
    private readonly object gate = new();

    private readonly List<Place> waiting = [];

    private readonly List<Place> returning = [];

    private int used;

    /// <inheritdoc />
    public IPromptPlace Enter(Action<int> waits)
    {
        Place place = new(this, waits);
        int? ahead;

        lock (gate)
        {
            ahead = Join(waiting, place, returning.Count);
        }

        if (ahead is { } others)
        {
            waits(others);
        }

        return place;
    }

    // Gives how many come before it when it has to wait. The caller holds the lock.
    private int? Join(List<Place> line, Place place, int before)
    {
        line.Add(place);
        Grant();
        return line.IndexOf(place) is int index and >= 0 ? before + index : null;
    }

    // The caller holds the lock.
    private void Grant()
    {
        while (used < limit() && (returning.FirstOrDefault() ?? waiting.FirstOrDefault()) is { } next)
        {
            _ = returning.Remove(next) || waiting.Remove(next);
            used++;
            next.Take();
        }
    }

    private sealed class Place(PromptPlaces owner, Action<int> waits) : IPromptPlace
    {
        private TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int lent;

        private bool isHeld;

        private bool isOver;

        public Task Ready
        {
            get
            {
                lock (owner.gate)
                {
                    return ready.Task;
                }
            }
        }

        // The caller holds the lock.
        public void Take()
        {
            isHeld = true;
            ready.TrySetResult();
        }

        public void Lend()
        {
            lock (owner.gate)
            {
                if (isOver || ++lent > 1)
                {
                    return;
                }

                // A tool that waits to have the place back can answer, as this one is waited for anyway.
                owner.returning.Remove(this);
                ready.TrySetResult();
                ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
                GiveUp();
            }
        }

        public async Task Return(CancellationToken cancellation = default)
        {
            Task back;
            int? ahead;

            lock (owner.gate)
            {
                if (isOver || --lent > 0)
                {
                    return;
                }

                back = ready.Task;
                ahead = owner.Join(owner.returning, this, 0);
            }

            if (ahead is { } others)
            {
                waits(others);
            }

            await back.WaitAsync(cancellation);
        }

        public void Dispose()
        {
            lock (owner.gate)
            {
                if (isOver)
                {
                    return;
                }

                isOver = true;
                _ = owner.returning.Remove(this) || owner.waiting.Remove(this);
                ready.TrySetResult();
                GiveUp();
            }
        }

        // The caller holds the lock.
        private void GiveUp()
        {
            if (isHeld)
            {
                isHeld = false;
                owner.used--;
                owner.Grant();
            }
        }
    }
}
