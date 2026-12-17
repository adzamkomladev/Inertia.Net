using System.Diagnostics;
using Microsoft.AspNetCore.Http;

namespace Inertia.Net;

/// <summary>
/// The <c>inertia.props.*</c> instruments for one render, one observation per top-level prop. Separate from the DevTools capture, so a
/// metrics listener leaves the writer's fast paths on: sizes come from the writer position around each top-level value, loaders are only
/// timed while <c>inertia.props.duration</c> listens, and decisions are added once per distinct tag set when the render ends. Reused by
/// its pooled <see cref="PropsWriter"/>.
/// </summary>
internal sealed class PropWorkMetrics(InertiaMetrics metrics)
{
    private readonly List<Bucket> _buckets = [];
    private List<(string Key, double Milliseconds, bool Ran)>? _shared;
    private string? _mount;
    private string _reason = Included, _layer = None, _outcome = Bypass;
    private bool _lazy;
    private int _loaders;
    private double _milliseconds;

    private const string Included = "included", None = "none", Bypass = "bypass";

    private struct Bucket(string reason, string layer, string outcome, bool lazy)
    {
        public readonly string Reason = reason, Layer = layer, Outcome = outcome;
        public readonly bool Lazy = lazy;
        public long Count, Loaders;
    }

    /// <summary>The path length of the top-level prop being written: a hook at this length is about the top-level prop itself.</summary>
    public int TopLength { get; private set; } = -1;

    /// <summary>The writer depth of top-level property names while sizes are recorded, otherwise -1.</summary>
    public int Depth { get; set; } = -1;

    /// <summary>The writer position after the current top-level property name, or -1 before it is written.</summary>
    public long ValueStart { get; set; } = -1;

    public bool SizeEnabled { get; private set; }

    public bool DurationEnabled { get; private set; }

    public PropWorkMetrics Start(string? mount)
    {
        _mount = mount;
        SizeEnabled = metrics.PropSizeEnabled;
        DurationEnabled = metrics.PropDurationEnabled;
        _buckets.Clear();
        _shared?.Clear();
        TopLength = -1;
        Depth = -1;
        return this;
    }

    /// <summary>Runs (or skips) a shared prop factory; its top-level prop is then counted as a loader.</summary>
    public object? Shared(string key, DevToolsCapture? capture, Func<HttpContext, object?> factory, HttpContext context, bool skip)
    {
        var started = DurationEnabled && !skip ? Stopwatch.GetTimestamp() : 0;
        var value = capture is not null ? capture.Shared(key, factory, context, skip) : skip ? null : factory(context);
        (_shared ??= []).Add((key, started == 0 ? 0 : Stopwatch.GetElapsedTime(started).TotalMilliseconds, !skip));
        return value;
    }

    /// <summary>A top-level prop left out before the walk (an unrequested key of an "only" partial reload).</summary>
    public void Excluded(InertiaProp? prop, string reason) => Add(reason, None, Bypass, prop?.HasLoader == true, 0);

    public void Enter(string key, object? value)
    {
        TopLength = key.Length;
        ValueStart = -1;
        _reason = Included;
        _layer = None;
        _outcome = Bypass;
        _lazy = value is InertiaProp { HasLoader: true } or InertiaPageWriter.LazyDotObject { Source.HasLoader: true };
        _loaders = 0;
        _milliseconds = 0;
        if (_shared is { Count: > 0 } shared)
        {
            foreach (var (sharedKey, milliseconds, ran) in shared)
            {
                if (!string.Equals(sharedKey, key, StringComparison.Ordinal)) continue;
                _lazy = true;
                if (ran) _loaders++;
                _milliseconds += milliseconds;
                break;
            }
        }
    }

    /// <summary>Why the top-level prop was left out (last reason wins).</summary>
    public void Skip(string reason) => _reason = reason;

    public void Loader()
    {
        _lazy = true;
        _loaders++;
    }

    /// <summary>A cached prop in the current top-level prop: the first one sets the layer and outcome.</summary>
    public void Cache(PropSource source, bool stale)
    {
        if (string.Equals(_layer, None, StringComparison.Ordinal))
        {
            _layer = DevToolsCapture.LayerName(source);
            _outcome = source == PropSource.Loader ? "miss" : stale ? "stale" : "fresh";
        }

        if (source == PropSource.Loader) Loader();
    }

    public void Time(TimeSpan elapsed) => _milliseconds += elapsed.TotalMilliseconds;

    public void Exit(long position)
    {
        long? bytes = ValueStart >= 0 && string.Equals(_reason, Included, StringComparison.Ordinal) ? position - ValueStart : null;
        if (bytes is not null || _milliseconds > 0) metrics.PropValue(_mount, _reason, _layer, _outcome, _lazy, bytes, _milliseconds);
        Add(_reason, _layer, _outcome, _lazy, _loaders);
        TopLength = -1;
    }

    private void Add(string reason, string layer, string outcome, bool lazy, int loaders)
    {
        var buckets = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_buckets);
        for (var i = 0; i < buckets.Length; i++)
        {
            ref var bucket = ref buckets[i];
            if (bucket.Lazy == lazy && string.Equals(bucket.Reason, reason, StringComparison.Ordinal) && string.Equals(bucket.Layer, layer, StringComparison.Ordinal)
                && string.Equals(bucket.Outcome, outcome, StringComparison.Ordinal))
            {
                bucket.Count++;
                bucket.Loaders += loaders;
                return;
            }
        }

        _buckets.Add(new Bucket(reason, layer, outcome, lazy) { Count = 1, Loaders = loaders });
    }

    /// <summary>Adds the render's decisions and loader counts, once per distinct tag set.</summary>
    public void Flush()
    {
        foreach (var bucket in _buckets)
            metrics.PropDecisions(_mount, bucket.Reason, bucket.Layer, bucket.Outcome, bucket.Lazy, bucket.Count, bucket.Loaders);
        _buckets.Clear();
        _shared?.Clear();
    }
}
