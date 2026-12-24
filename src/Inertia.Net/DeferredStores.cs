using Microsoft.Extensions.Hosting;

namespace Inertia.Net;

/// <summary>
/// Cache writes that finish after their page was sent: the value is already in the page, so the visitor need not wait for the store. The
/// writes under way are bounded, by number and by bytes, however slow the store is; past the bound a page waits for its own. A removal
/// still waits for the writes of what it removes (see <see cref="InertiaCaching.BeginMutationAsync(string)"/>), and so does shutdown.
/// </summary>
internal sealed class DeferredStores : IHostedService
{
    /// <summary>A page with more writes than this waits for them: the next page would compete with them for the store.</summary>
    internal const int MaxPerPage = 16;
    internal const int MaxStores = 256;
    internal const long MaxBytes = 16 * 1024 * 1024;
    // Without a request to cancel it, a store that hangs would hold its key's fill for good.
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();
    private int _stores;
    private long _bytes;
    private bool _stopping;
    private TaskCompletionSource? _drained;

    /// <summary>
    /// Takes over <paramref name="stores"/>, which never fail, and <paramref name="cancellation"/>, which they observe. False, and nothing
    /// is taken over, when too many are under way.
    /// </summary>
    public bool TryAdd(Task[] stores, long bytes, CancellationTokenSource cancellation)
    {
        if (stores.Length > MaxPerPage) return false;
        lock (_gate)
        {
            if (_stopping || _stores + stores.Length > MaxStores || _bytes + bytes > MaxBytes) return false;
            _stores += stores.Length;
            _bytes += bytes;
        }

        _ = FinishAsync(stores, bytes, cancellation);
        return true;
    }

    private async Task FinishAsync(Task[] stores, long bytes, CancellationTokenSource cancellation)
    {
        cancellation.CancelAfter(Timeout);
        await Task.WhenAll(stores).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        cancellation.Dispose();
        lock (_gate)
        {
            _stores -= stores.Length;
            _bytes -= bytes;
            if (_stores != 0) return;
            _drained?.TrySetResult();
            _drained = null;
        }
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_gate) _stopping = true;
        return WhenIdleAsync().WaitAsync(cancellationToken);
    }

    internal Task WhenIdleAsync()
    {
        lock (_gate) return _stores == 0 ? Task.CompletedTask : (_drained ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
    }
}
