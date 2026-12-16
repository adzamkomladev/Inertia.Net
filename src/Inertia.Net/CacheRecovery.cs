using System.Runtime.CompilerServices;

namespace Inertia.Net;

internal sealed partial class InertiaCaching
{
    // Tie the retry budget to the original claim, not to the cache key. Late waiters see the same election
    // even if the replacement has already finished; a future independent request has a new budget.
    private ConditionalWeakTable<TaskCompletionSource<byte[]?>, Recovery>? _recoveries;

    private sealed class Recovery
    {
        public TaskCompletionSource<byte[]?>? Next;
        public bool Exhausted;
    }

    internal bool TryRecover(InertiaCacheKey key, string[] tags, ref TaskCompletionSource<byte[]?> completion, RenderAdmission? admission = null)
    {
        var groups = LazyInitializer.EnsureInitialized(ref _recoveries, static () => new());
        var group = groups.GetOrCreateValue(completion);
        lock (group)
        {
            if (group.Exhausted) return false;
            if (group.Next is not null)
            {
                completion = group.Next;
                return false;
            }

            var elected = admission is null ? TryBeginFill(key, tags, out completion) : admission.Begin(this, key, out completion);
            group.Next = completion;
            if (elected) groups.GetOrCreateValue(completion).Exhausted = true;
            return elected;
        }
    }

    internal static Task BackoffAsync(CancellationToken token) => Task.Delay(Random.Shared.Next(5, 26), token);
}
