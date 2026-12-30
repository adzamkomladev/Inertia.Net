using System.Diagnostics;
using System.Collections.Immutable;
using System.Diagnostics.Metrics;

namespace Inertia.Net;

/// <summary>Names for collecting Inertia.Net telemetry, e.g. <c>.WithMetrics(m =&gt; m.AddMeter(InertiaDiagnostics.MeterName))</c> in OpenTelemetry.</summary>
public static class InertiaDiagnostics
{
    /// <summary>The <see cref="Meter"/> name: <c>inertia.page.*</c>, <c>inertia.props.*</c>, <c>inertia.cache.*</c> and <c>inertia.ssr.*</c> instruments.</summary>
    public const string MeterName = "Inertia.Net";

    /// <summary>The <see cref="System.Diagnostics.ActivitySource"/> name: <c>inertia.render</c>, <c>inertia.prop</c> (one per loader, tagged <c>inertia.prop</c> with its path) and <c>inertia.ssr</c> activities.</summary>
    public const string ActivitySourceName = "Inertia.Net";

    internal static readonly ActivitySource ActivitySource = new(ActivitySourceName);
}

/// <summary>
/// The Inertia.Net instruments. Every tag value is bounded (no URLs, component names or user data); each recording is skipped
/// unless a listener enabled the instrument.
/// </summary>
internal sealed class InertiaMetrics
{
    private readonly Histogram<double> _pageDuration;
    private readonly Histogram<long> _pageSize;
    private readonly Counter<long> _overBudget;
    private readonly Histogram<double> _ssrDuration;
    private readonly Histogram<double> _ssrQueueDuration;
    private readonly UpDownCounter<long> _ssrActive;
    private readonly Counter<long> _ssrOutcomes;
    private readonly Histogram<long> _ssrResponseSize;
    private readonly Counter<long> _circuitTransitions;
    private readonly Counter<long> _processRestarts;
    private readonly Counter<long> _rescued;
    private readonly Counter<long> _droppedRefreshes;
    private readonly Counter<long> _outputCacheBypasses;
    private readonly Counter<long> _propLookups;
    private readonly Counter<long> _rowEvents;
    private readonly Histogram<double> _propLookupDuration;
    private readonly Histogram<double> _cacheStageDuration;
    private readonly Counter<long> _batchFallbacks;
    private readonly Counter<long>[] _backplane;
    private readonly Counter<long> _stores, _rejectedBytes, _transferred, _decoded, _oversizedReads, _unused, _joins, _retries;
    private readonly UpDownCounter<long> _retained, _waiters, _refreshActive;
    private readonly Histogram<double> _refreshLag;
    private readonly Histogram<long> _valueBytes;
    private readonly Histogram<double> _valueDuration;
    private readonly Counter<long> _propDecisions, _loaders;
    private Func<IEnumerable<Measurement<int>>>[] _circuitStates = [];

    public InertiaMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(InertiaDiagnostics.MeterName);
        _stores = meter.CreateCounter<long>("inertia.cache.stores", "{store}", "Storage attempts and outcomes; unconfirmed writes are not admissions.");
        _rejectedBytes = meter.CreateCounter<long>("inertia.cache.rejected", "By", "Payload bytes refused by a cache.");
        _retained = meter.CreateUpDownCounter<long>("inertia.cache.retained", "By", "Estimated retained bytes for observed cache entries.");
        _unused = meter.CreateCounter<long>("inertia.cache.evicted.unused", "{entry}", "Observed cache entries evicted before reuse.");
        _transferred = meter.CreateCounter<long>("inertia.cache.transferred", "By", "Encoded bytes read from the cache store.");
        _oversizedReads = meter.CreateCounter<long>("inertia.cache.read.over_budget", description: "Cache entries skipped before decoding due to a read budget.");
        _decoded = meter.CreateCounter<long>("inertia.cache.decoded", "By", "Decoded bytes returned by the cache store.");
        _joins = meter.CreateCounter<long>("inertia.cache.joined", "{join}", "Requests joining pending cache work.");
        _waiters = meter.CreateUpDownCounter<long>("inertia.cache.waiters", "{waiter}", "Requests waiting for pending cache work.");
        _retries = meter.CreateCounter<long>("inertia.cache.producer.retries", "{retry}", "New producers following unsuccessful fills.");
        _refreshActive = meter.CreateUpDownCounter<long>("inertia.cache.refresh.active", "{worker}", "Workers processing queued refreshes.");
        _refreshLag = meter.CreateHistogram<double>("inertia.cache.refresh.lag", "s", "Time between refresh enqueue and worker start.");
        _valueBytes = meter.CreateHistogram<long>("inertia.props.size", "By", "Serialized UTF-8 bytes per top-level prop value, including its children.");
        _valueDuration = meter.CreateHistogram<double>("inertia.props.duration", "s", "Time resolving top-level props: their loaders, shared factories and cache lookups, including those of nested props.");
        _propDecisions = meter.CreateCounter<long>("inertia.props.decisions", "{prop}", "Inclusion and exclusion decisions per top-level prop.");
        _loaders = meter.CreateCounter<long>("inertia.props.loaders", "{loader}", "Loader executions, tagged with their top-level prop's decision.");
        _pageDuration = meter.CreateHistogram<double>("inertia.page.duration", "s", "Time to compose and write an Inertia response.");
        _overBudget = meter.CreateCounter<long>("inertia.page.over_budget", description: "Page responses exceeding the configured JSON size budget.");
        _pageSize = meter.CreateHistogram<long>("inertia.page.size", "By", "Size of the page JSON.");
        _ssrDuration = meter.CreateHistogram<double>("inertia.ssr.duration", "s", "Time spent on server-side rendering, including the wait for a slot.");
        _ssrQueueDuration = meter.CreateHistogram<double>("inertia.ssr.queue.duration", "s", "Time a render waited for a free slot.");
        _ssrActive = meter.CreateUpDownCounter<long>("inertia.ssr.active", "{render}", "Renders in flight to SSR servers.");
        _ssrOutcomes = meter.CreateCounter<long>("inertia.ssr.outcomes", "{render}", "Server-side render outcomes by reason.");
        _ssrResponseSize = meter.CreateHistogram<long>("inertia.ssr.response.size", "By", "Size of SSR server responses.");
        _circuitTransitions = meter.CreateCounter<long>("inertia.ssr.circuit.transitions", "{transition}", "SSR circuit state changes.");
        _processRestarts = meter.CreateCounter<long>("inertia.ssr.process.restarts", "{restart}", "Managed Node SSR process restarts.");
        _rescued = meter.CreateCounter<long>("inertia.props.rescued", "{prop}", "Props whose loader failed and that were rescued (left out and listed in rescuedProps).");
        _droppedRefreshes = meter.CreateCounter<long>("inertia.cache.refresh.dropped", "{refresh}", "Cache refreshes dropped because the background queue is full or stopping.");
        _outputCacheBypasses = meter.CreateCounter<long>("inertia.output_cache.bypasses", "{response}",
            "Requests for which the Inertia output-cache policy vetoed lookup or storage.");
        _rowEvents = meter.CreateCounter<long>("inertia.props.changed_rows", "{event}", "Row comparison, retention and fallback events.");
        _propLookups = meter.CreateCounter<long>("inertia.cache.prop.lookups", "{lookup}", "Prop cache key lookups by outcome.");
        _propLookupDuration = meter.CreateHistogram<double>("inertia.cache.prop.lookup.duration", "s", "Time until the prop cache store answers.");
        _cacheStageDuration = meter.CreateHistogram<double>("inertia.cache.stage.duration", "s", "Time spent reading dependencies and serving SSR cache work.");
        _batchFallbacks = meter.CreateCounter<long>("inertia.cache.batch.fallbacks", "{batch}", "Dependency batches that required individual reads.");
        _backplane =
        [
            meter.CreateCounter<long>("inertia.live.backplane.published", "{message}", "Live messages sent to the backplane."),
            meter.CreateCounter<long>("inertia.live.backplane.received", "{message}", "Live messages from other processes delivered by this instance."),
            meter.CreateCounter<long>("inertia.live.backplane.resyncs", "{resync}", "Backplane gaps after which this instance's live clients reconnect."),
            meter.CreateCounter<long>("inertia.live.backplane.oversize", "{message}", "Live messages sent without values: over the size limit (outcome=reload) or whose stored copy was gone (outcome=missing)."),
            meter.CreateCounter<long>("inertia.live.backplane.errors", "{error}", "Backplane publish, delivery and resync failures and malformed messages."),
        ];
        meter.CreateObservableGauge("inertia.ssr.circuit.state", () => _circuitStates.SelectMany(static states => states()), "{state}", "SSR circuit state per server: 0 closed, 1 half-open, 2 open.");
    }

    /// <summary>Supplies the per-server circuit states for the observable gauge (one source per mount's SSR gateway).</summary>
    public void ObserveCircuits(Func<IEnumerable<Measurement<int>>> states) => ImmutableInterlocked.Update(ref _circuitStates, (all, add) => [.. all, add], states);

    public bool PageDurationEnabled => _pageDuration.Enabled;

    internal readonly struct Stage(Histogram<double> duration, string stage, string store, string count) : IDisposable
    {
        private readonly long _start = Stopwatch.GetTimestamp();

        public void Dispose()
        {
            if (duration is null) return;
            duration.Record(Stopwatch.GetElapsedTime(_start).TotalSeconds, new("inertia.cache.stage", stage),
                new("inertia.cache.store", store), new("inertia.cache.count", count));
        }
    }

    internal Stage MeasureCache(string stage, IInertiaCacheStore store, int count = 1) =>
        !_cacheStageDuration.Enabled ? default : new(_cacheStageDuration, stage,
            store is ICombinedCacheReads builtIn ? builtIn.StoreName : store is MemoryInertiaCacheStore ? "memory" : "custom",
            count switch { 1 => "1", <= 4 => "2-4", <= 16 => "5-16", _ => "17+" });

    internal void BatchFallback(string store, string reason) =>
        _batchFallbacks.Add(1, new("inertia.cache.store", store), new("inertia.cache.reason", reason));

    internal bool StorageEnabled => _stores.Enabled || _rejectedBytes.Enabled || RetentionEnabled;
    internal bool RetentionEnabled => _retained.Enabled || _unused.Enabled;
    internal bool RefreshLagEnabled => _refreshLag.Enabled;
    internal bool PropWorkEnabled => _valueBytes.Enabled || _valueDuration.Enabled || _propDecisions.Enabled || _loaders.Enabled;
    internal bool PropSizeEnabled => _valueBytes.Enabled;
    internal bool PropDurationEnabled => _valueDuration.Enabled;

    private static TagList PropTags(string? mount, string reason, string layer, string outcome, bool lazy)
    {
        var tags = Tags(mount, new("inertia.prop.input", lazy ? "loader" : "eager"));
        tags.Add("inertia.prop.reason", reason);
        tags.Add("inertia.cache.layer", layer);
        tags.Add("outcome", outcome);
        return tags;
    }

    /// <summary>One top-level prop's size and resolve time.</summary>
    internal void PropValue(string? mount, string reason, string layer, string outcome, bool lazy, long? bytes, double milliseconds)
    {
        var tags = PropTags(mount, reason, layer, outcome, lazy);
        if (bytes is { } length) _valueBytes.Record(length, tags);
        if (milliseconds > 0) _valueDuration.Record(milliseconds / 1000, tags);
    }

    /// <summary>A render's top-level props with one tag set, and the loaders they ran.</summary>
    internal void PropDecisions(string? mount, string reason, string layer, string outcome, bool lazy, long count, long loaders)
    {
        if (!_propDecisions.Enabled && (loaders == 0 || !_loaders.Enabled)) return;
        var tags = PropTags(mount, reason, layer, outcome, lazy);
        _propDecisions.Add(count, tags);
        if (loaders > 0) _loaders.Add(loaders, tags);
    }

    private static KeyValuePair<string, object?> Kind(string kind) => new("inertia.cache.kind", kind);
    private static TagList CacheTags(InertiaCacheEntryKind kind, string layer) =>
        new() { Kind(kind == InertiaCacheEntryKind.Ssr ? "ssr" : "prop"), { "inertia.cache.layer", layer } };

    internal void Store(InertiaCacheEntryKind kind, string layer, string outcome, long bytes = 0)
    {
        if (!_stores.Enabled && !_rejectedBytes.Enabled) return;
        var tags = CacheTags(kind, layer);
        tags.Add("outcome", outcome);
        _stores.Add(1, tags);
        if (outcome == "rejected") _rejectedBytes.Add(bytes, tags);
    }

    internal void Retain(InertiaCacheEntryKind kind, string layer, long bytes, bool unused = false)
    {
        if (!RetentionEnabled) return;
        var tags = CacheTags(kind, layer);
        _retained.Add(bytes, tags);
        if (unused) _unused.Add(1, tags);
    }

    internal void OverBudget(InertiaCacheEntryKind kind, string layer, long transferred)
    {
        Transfer(kind, layer, transferred, 0);
        if (_oversizedReads.Enabled) _oversizedReads.Add(1, CacheTags(kind, layer));
    }

    internal void Transfer(InertiaCacheEntryKind kind, string layer, long transferred, long decoded)
    {
        if (!_transferred.Enabled && !_decoded.Enabled) return;
        var tags = CacheTags(kind, layer);
        _transferred.Add(transferred, tags);
        _decoded.Add(decoded, tags);
    }

    internal void Join(string kind)
    {
        _joins.Add(1, Kind(kind));
        _waiters.Add(1, Kind(kind));
    }

    internal void Leave(string kind) => _waiters.Add(-1, Kind(kind));
    internal Task<byte[]?> WaitAsync(Task<byte[]?> task, string kind, CancellationToken token) =>
        _joins.Enabled || _waiters.Enabled ? ObserveWaitAsync(task, kind, token) : task.WaitAsync(token);

    private async Task<byte[]?> ObserveWaitAsync(Task<byte[]?> task, string kind, CancellationToken token)
    {
        Join(kind);
        try { return await task.WaitAsync(token); }
        finally { Leave(kind); }
    }

    internal void Retry(string kind) => _retries.Add(1, Kind(kind));
    internal void RefreshActive(string kind, int delta) => _refreshActive.Add(delta, Kind(kind));
    internal void RefreshLag(string kind, TimeSpan lag) => _refreshLag.Record(lag.TotalSeconds, Kind(kind));

    // Boxed once: a bool tag value would otherwise be boxed on every recorded render.
    private static readonly object True = true, False = false;

    public void RecordPage(double seconds, long bytes, bool json, bool partial, string? mount = null, int? budget = null)
    {
        var tags = Tags(mount, new("inertia.response", json ? "json" : "html"));
        if (_pageSize.Enabled)
        {
            _pageSize.Record(bytes, tags);
        }

        var overBudget = bytes > budget && _overBudget.Enabled;
        if (_pageDuration.Enabled || overBudget)
        {
            tags.Add("inertia.partial", partial ? True : False);
            if (overBudget) _overBudget.Add(1, tags);
            if (_pageDuration.Enabled) _pageDuration.Record(seconds, tags);
        }
    }

    // The inertia.mount tag is only added for a named mount, so the default mount's series are unchanged.
    private static TagList Tags(string? mount, KeyValuePair<string, object?> tag)
    {
        var tags = new TagList { tag };
        if (mount is not null) tags.Add(MountTag, mount);
        return tags;
    }

    internal const string MountTag = "inertia.mount";

    public bool SsrDurationEnabled => _ssrDuration.Enabled;

    public void RecordSsr(double seconds, string outcome, string? mount = null)
    {
        if (_ssrDuration.Enabled)
        {
            _ssrDuration.Record(seconds, Tags(mount, new("inertia.ssr.outcome", outcome)));
        }
    }

    public void RecordOutcome(string outcome, string reason, string? mount = null)
    {
        if (_ssrOutcomes.Enabled)
        {
            var tags = Tags(mount, new("inertia.ssr.outcome", outcome));
            tags.Add("inertia.ssr.reason", reason);
            _ssrOutcomes.Add(1, tags);
        }
    }

    public bool QueueDurationEnabled => _ssrQueueDuration.Enabled;

    public void RecordQueue(double seconds) => _ssrQueueDuration.Record(seconds);

    public void SsrStarted() => _ssrActive.Add(1);

    public void SsrEnded() => _ssrActive.Add(-1);

    public void RecordResponseSize(long bytes)
    {
        if (_ssrResponseSize.Enabled)
        {
            _ssrResponseSize.Record(bytes);
        }
    }

    public void RecordTransition(string endpoint, SsrCircuitState state)
    {
        if (_circuitTransitions.Enabled)
        {
            _circuitTransitions.Add(1, new KeyValuePair<string, object?>("inertia.ssr.endpoint", endpoint), new KeyValuePair<string, object?>("to", StateName(state)));
        }
    }

    public void RecordRestart(string cause)
    {
        if (_processRestarts.Enabled)
        {
            _processRestarts.Add(1, new KeyValuePair<string, object?>("cause", cause));
        }
    }

    public void RecordRescued()
    {
        if (_rescued.Enabled)
        {
            _rescued.Add(1);
        }
    }

    public void RecordDroppedRefresh(string kind)
    {
        if (_droppedRefreshes.Enabled)
        {
            _droppedRefreshes.Add(1, new KeyValuePair<string, object?>("inertia.cache.kind", kind));
        }
    }

    internal bool RowEventsEnabled => _rowEvents.Enabled;

    internal void RecordRows(string outcome)
    {
        if (_rowEvents.Enabled) _rowEvents.Add(1, new KeyValuePair<string, object?>("inertia.rows.outcome", outcome));
    }

    public void RecordOutputCacheBypass(string stage, string reason, string? mount)
    {
        if (!_outputCacheBypasses.Enabled) return;
        var tags = Tags(mount, new("inertia.cache.stage", stage));
        tags.Add("inertia.cache.reason", reason);
        _outputCacheBypasses.Add(1, tags);
    }

    public bool PropLookupDurationEnabled => _propLookupDuration.Enabled;

    public void RecordPropLookup(string outcome, long started, string? mount)
    {
        if (!_propLookups.Enabled && started == 0) return;
        var tags = Tags(mount, new("outcome", outcome));
        if (_propLookups.Enabled) _propLookups.Add(1, tags);
        if (started != 0) _propLookupDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds, tags);
    }

    internal const int BackplanePublished = 0, BackplaneReceived = 1, BackplaneResyncs = 2, BackplaneOversize = 3, BackplaneErrors = 4;

    /// <summary>Counts one backplane message, tagged <c>inertia.live.backplane</c> and, for oversize and errors, <c>outcome</c> or <c>error.type</c>.</summary>
    public void RecordBackplane(int instrument, string backplane, string? detail = null)
    {
        var counter = _backplane[instrument];
        if (!counter.Enabled) return;
        var tags = new TagList { { "inertia.live.backplane", backplane } };
        if (detail is not null) tags.Add(instrument == BackplaneErrors ? "error.type" : "outcome", detail);
        counter.Add(1, tags);
    }

    internal static string StateName(SsrCircuitState state) => state switch
    {
        SsrCircuitState.Closed => "closed",
        SsrCircuitState.HalfOpen => "half-open",
        _ => "open",
    };
}
