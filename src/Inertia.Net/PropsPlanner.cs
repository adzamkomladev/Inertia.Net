using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Inertia.Net;

/// <summary>
/// Starts the loaders of <see cref="InertiaProp.Parallel"/> props before the props walk reaches them, at most
/// <see cref="InertiaPropsOptions.MaxConcurrency"/> at a time. The walk still writes values and collects metadata in protocol order;
/// it takes each started task instead of calling the loader. One instance per render that has parallel props.
/// </summary>
/// <remarks>
/// A render plans a handful of props, so they are found by a scan of the planned list (only parallel props are ever planned), and the
/// concurrency gate exists only when more props are planned than may run at once.
/// </remarks>
internal sealed partial class PropsPlanner : IDisposable
{
    private readonly CancellationTokenSource _cancellation;
    private readonly InertiaPageWriter _owner;
    private readonly IServiceProvider _services;
    private readonly PendingStores _stores;
    private readonly List<Planned> _planned = [];
    private SemaphoreSlim? _gate;
    private int _startable; // planned props that are not duplicates
    private volatile bool _failed;

    public PropsPlanner(InertiaPageWriter owner, IServiceProvider services, PendingStores stores, CancellationToken requestAborted)
    {
        _owner = owner;
        _services = services;
        _stores = stores;
        _cancellation = requestAborted.CanBeCanceled ? CancellationTokenSource.CreateLinkedTokenSource(requestAborted) : new CancellationTokenSource();
    }

    /// <summary>A started loader failed without being rescued; the others were cancelled and the render fails.</summary>
    public bool Failed => _failed;

    public CancellationToken Token => _cancellation.Token;

    /// <summary>
    /// Plans a prop the walk will resolve, in protocol order. An instance added twice is not planned: it resolves at each path. A cached
    /// prop's pending <paramref name="lookup"/> is awaited first: a hit is the task's result, and the loader does not run.
    /// </summary>
    public void Add(InertiaProp prop, string path, Task<CachedProp?>? lookup = null)
    {
        if (Find(prop) is { } existing)
        {
            if (!existing.Duplicate)
            {
                existing.Duplicate = true;
                _startable--;
            }

            return;
        }

        _planned.Add(new Planned(prop, path) { Lookup = lookup });
        _startable++;
    }

    /// <summary>Starts every planned loader; the ones beyond the concurrency limit wait for a slot in order.</summary>
    public void Start()
    {
        var max = _owner.Options.Props.MaxConcurrency;
        if (_startable > max)
        {
            _gate = new SemaphoreSlim(max, max);
        }

        foreach (var planned in _planned)
        {
            if (planned.Duplicate)
            {
                continue; // resolves at each of its paths instead
            }

            planned.Task = RunAsync(planned);
        }
    }

    /// <summary>Whether <paramref name="prop"/> has a started task the walk has not taken yet.</summary>
    public bool IsPlanned(InertiaProp prop) => Started(prop) is not null;

    /// <summary>How long the planned loader of <paramref name="prop"/> ran, once its task has completed.</summary>
    public TimeSpan Elapsed(InertiaProp prop) => Find(prop)?.Elapsed ?? TimeSpan.Zero;

    /// <summary>The started loader of <paramref name="prop"/>, handed out once.</summary>
    public bool TryTake(InertiaProp prop, out Task<object?> task)
    {
        if (Started(prop) is { } planned)
        {
            planned.Taken = true;
            task = planned.Task!;
            return true;
        }

        task = null!;
        return false;
    }

    // A prop added twice resolves at each of its paths instead (its one entry is marked Duplicate and never started).
    private Planned? Started(InertiaProp prop) =>
        prop.IsParallel && Find(prop) is { Duplicate: false, Taken: false, Task: not null } planned ? planned : null;

    private Planned? Find(InertiaProp prop)
    {
        foreach (var planned in _planned)
        {
            if (ReferenceEquals(planned.Prop, prop))
            {
                return planned;
            }
        }

        return null;
    }

    /// <summary>
    /// Waits for every started loader, so none outlives the render (and the request's services). With <paramref name="cancel"/> the
    /// loaders still running are cancelled first.
    /// </summary>
    public async ValueTask DrainAsync(bool cancel)
    {
        if (cancel)
        {
            Cancel();
        }

        foreach (var planned in _planned)
        {
            Task? task = planned.Task; // awaited as a Task: Task<T> rejects SuppressThrowing at runtime (CA2261)
            if (task is not null)
            {
                await task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                _ = task.Exception; // observed: the walk reports failures itself
                if (planned.Failure is { } failure)
                {
                    LogFailed(_owner.Logger, failure.SourceException, planned.Path);
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Parallel Inertia prop '{Path}' failed to resolve.")]
    private static partial void LogFailed(ILogger logger, Exception exception, string path);

    /// <summary>The failure of the first planned prop, in protocol order, that failed without being rescued.</summary>
    public ExceptionDispatchInfo? FirstFailure()
    {
        foreach (var planned in _planned)
        {
            if (planned.Failure is { } failure)
            {
                return failure;
            }
        }

        return null;
    }

    public void Dispose()
    {
        _cancellation.Dispose();
        _gate?.Dispose();
    }

    private async Task<object?> RunAsync(Planned planned)
    {
        var cancellationToken = _cancellation.Token;
        var started = Stopwatch.GetTimestamp();
        if (planned.Lookup is { } lookup && await lookup is { } hit)
        {
            planned.Elapsed = Stopwatch.GetElapsedTime(started);
            return hit;
        }

        var gate = _gate;
        if (gate is not null)
        {
            await gate.WaitAsync(cancellationToken);
        }

        // Timed from the slot, not from the wait for one; the activity is null (no allocation) without a listener.
        started = Stopwatch.GetTimestamp();
        using var activity = InertiaDiagnostics.ActivitySource.StartActivity("inertia.prop");
        activity?.SetTag("inertia.prop", planned.Path);
        try
        {
            // A parallel loader runs beside the others, so a scoped one gets its own scope (its own DbContext).
            await using var scope = planned.Prop.UsesServices ? _services.CreateAsyncScope() : default(AsyncServiceScope?);
            var services = scope?.ServiceProvider;
            return await (planned.Prop.Caching is null
                ? planned.Prop.ResolveAsync(services, cancellationToken)
                : _owner.LoadCachedPropAsync(planned.Prop, services, _stores, cancellationToken));
        }
        catch (Exception ex) when (!planned.Prop.ShouldRescue && !(ex is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            // The render fails either way: stop the other loaders instead of waiting for them.
            planned.Failure = ExceptionDispatchInfo.Capture(ex);
            _failed = true;
            Cancel();
            throw;
        }
        finally
        {
            planned.Elapsed = Stopwatch.GetElapsedTime(started);
            gate?.Release();
        }
    }

    private void Cancel()
    {
        try
        {
            _cancellation.Cancel();
        }
        catch (AggregateException)
        {
            // A loader's cancellation callback threw; the loaders are still awaited and their own failures reported.
        }
    }

    private sealed class Planned(InertiaProp prop, string path)
    {
        public InertiaProp Prop { get; } = prop;

        public string Path { get; } = path;

        public Task<object?>? Task { get; set; }

        public Task<CachedProp?>? Lookup { get; init; }

        public ExceptionDispatchInfo? Failure { get; set; }

        public TimeSpan Elapsed { get; set; }

        public bool Duplicate { get; set; }

        public bool Taken { get; set; }
    }
}
