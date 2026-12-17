namespace Inertia.Net;

internal sealed partial class InertiaCaching
{
    // Each singleton has exactly one store namespace. Never retain a completed lookup, even for one scheduler turn.
    private readonly PendingReads? _reads;
    private readonly record struct ReadKey(InertiaCacheKey Key, long Stamp, long Generation, long Written);
    private readonly record struct Answer(ReadOnlyMemory<byte>? Value, Exception? Failure = null, string? Fence = null);

    private ReadKey ReadIdentity(InertiaCacheKey key, long stamp, long generation) =>
        new(key, stamp, generation, Volatile.Read(ref _written[Slot(key)]));

    private sealed class PendingReads(InertiaMetrics? metrics)
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<ReadKey, Slot> _pending = [];

        private sealed class Operation : IDisposable
        {
            public readonly CancellationTokenSource Stop = new();
            public readonly List<Slot> Slots = [];
            public int Readers;
            public bool Closed;
            public void Dispose() => Stop.Dispose();
        }

        private sealed class Slot(ReadKey key, Operation owner)
        {
            public readonly ReadKey Key = key;
            public readonly Operation Owner = owner;
            public readonly TaskCompletionSource<Answer> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public async ValueTask<Answer[]> ReadAsync(IInertiaCacheStore store, ReadKey[] keys, CancellationToken token, IInertiaFencedPropStore? fenced = null)
        {
            token.ThrowIfCancellationRequested();
            Operation? elected = null;
            var slots = new Slot[keys.Length];
            lock (_gate)
            {
                for (var i = 0; i < keys.Length; i++)
                {
                    if (!_pending.TryGetValue(keys[i], out var slot))
                    {
                        elected ??= new();
                        slot = new(keys[i], elected);
                        elected.Slots.Add(slot);
                        // Overflow still goes out in this batch, but is not available for joining.
                        if (_pending.Count < 1024) _pending.Add(keys[i], slot);
                    }
                    slot.Owner.Readers++;
                    slots[i] = slot;
                }
            }

            foreach (var slot in slots)
                if (slot.Owner != elected) metrics?.Join(slot.Key.Key.Kind == InertiaCacheEntryKind.Ssr ? "ssr" : "prop");
            if (elected is not null) _ = FetchAsync(store, elected, fenced);
            try
            {
                var answers = new Answer[slots.Length];
                for (var i = 0; i < slots.Length; i++)
                    answers[i] = await slots[i].Result.Task.WaitAsync(token);
                token.ThrowIfCancellationRequested();
                return answers;
            }
            finally
            {
                foreach (var slot in slots)
                {
                    var operation = slot.Owner;
                    if (operation != elected) metrics?.Leave(slot.Key.Key.Kind == InertiaCacheEntryKind.Ssr ? "ssr" : "prop");
                    lock (_gate)
                    {
                        if (--operation.Readers != 0 || !Close(operation)) continue;
                    }
                    // The last reader disconnected. Detach first, then run store callbacks outside the lock.
                    try { await operation.Stop.CancelAsync(); }
                    catch (AggregateException) { }
                    finally { operation.Dispose(); }
                }
            }
        }

        private bool Close(Operation operation)
        {
            if (operation.Closed) return false;
            operation.Closed = true;
            foreach (var slot in operation.Slots)
                if (_pending.TryGetValue(slot.Key, out var current) && current == slot) _pending.Remove(slot.Key);
            return true;
        }

        private async Task FetchAsync(IInertiaCacheStore store, Operation operation, IInertiaFencedPropStore? fenced)
        {
            var slots = operation.Slots;
            ReadOnlyMemory<byte>?[]? values = null;
            string? fence = null;
            Exception? failure = null;
            try
            {
                if (fenced is not null && slots.TrueForAll(static slot => slot.Key.Key.Kind == InertiaCacheEntryKind.Prop))
                {
                    var keys = new InertiaCacheKey[slots.Count];
                    for (var i = 0; i < keys.Length; i++) keys[i] = slots[i].Key.Key;
                    (values, fence) = await fenced.GetFencedAsync(keys, operation.Stop.Token);
                    if (values.Length != slots.Count) throw new InvalidDataException("Incomplete cache batch.");
                }
                else if (slots.Count == 1)
                {
                    var one = await store.GetAsync(slots[0].Key.Key, operation.Stop.Token);
                    values = [one is null ? (ReadOnlyMemory<byte>?)null : one];
                }
                else
                {
                    var keys = slots.Select(static slot => slot.Key.Key).ToArray();
                    values = await ((IInertiaBulkPropStore)store).GetManyAsync(keys, operation.Stop.Token);
                    if (values.Length != slots.Count) throw new InvalidDataException("Incomplete cache batch.");
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }

            bool dispose;
            lock (_gate) dispose = Close(operation);
            if (dispose) operation.Dispose();
            for (var i = 0; i < slots.Count; i++)
                slots[i].Result.SetResult(failure is null ? new(values![i], null, fence) : new(null, failure));
        }
    }

    private async ValueTask<ReadOnlyMemory<byte>?> SharedReadAsync(InertiaCacheKey key, string[] tags, long generation,
        InertiaLocalCache? local, PropCaching? settings, CancellationToken token)
    {
        var id = ReadIdentity(key, InvalidationStamp(key, tags), generation);
        var answer = (await _reads!.ReadAsync(Store, [id], token, key.Kind == InertiaCacheEntryKind.Prop ? Fenced : null))[0];
        if (answer.Failure is { } failure) throw failure;
        if (answer.Value is null && answer.Fence is { } fence) RecordMiss(key, fence);
        if (answer.Value is { } bytes && settings?.Accepts(bytes.Length) != false)
            local?.Offer(key, tags, bytes, generation, Now());
        return answer.Value;
    }
}
