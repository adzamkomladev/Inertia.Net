using System.Diagnostics;
using System.Buffers;
using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Inertia.Net;

/// <summary>A prop entry with its declared value type and optional member serializer.</summary>
internal readonly record struct PropEntry(string Key, object? Value, Type Type, JsonTypeInfo? Serializer = null);

/// <summary>
/// Port of inertia-laravel 3.x <c>PropsResolver</c> (docs/protocol.md §4): one walk that filters, resolves,
/// writes the props to JSON and collects the page metadata. Used by one render at a time: the page writer pools instances, and
/// <see cref="Begin"/> and <see cref="Clear"/> bracket each render.
/// </summary>
internal sealed partial class PropsWriter
{
    private const int MaxRetainedPath = 1024;
    private const int MaxBulkCandidates = 64; // one bit per candidate in BulkTaken

    // Fixed metadata keys, encoded once: ASCII letters, which every encoder writes the same.
    private static readonly JsonEncodedText SharedPropsName = JsonEncodedText.Encode("sharedProps"), MergePropsName = JsonEncodedText.Encode("mergeProps"),
        PrependPropsName = JsonEncodedText.Encode("prependProps"), DeepMergePropsName = JsonEncodedText.Encode("deepMergeProps"),
        MatchPropsOnName = JsonEncodedText.Encode("matchPropsOn"), DeferredPropsName = JsonEncodedText.Encode("deferredProps"),
        RescuedPropsName = JsonEncodedText.Encode("rescuedProps"), ScrollPropsName = JsonEncodedText.Encode("scrollProps"),
        OncePropsName = JsonEncodedText.Encode("onceProps"), PropName = JsonEncodedText.Encode("prop"),
        ExpiresAtName = JsonEncodedText.Encode("expiresAt"), PageNameName = JsonEncodedText.Encode("pageName"),
        PreviousPageName = JsonEncodedText.Encode("previousPage"), NextPageName = JsonEncodedText.Encode("nextPage"),
        CurrentPageName = JsonEncodedText.Encode("currentPage"), ResetName = JsonEncodedText.Encode("reset"),
        LivePropsName = JsonEncodedText.Encode("liveProps"), ListenersName = JsonEncodedText.Encode("listeners"),
        ChannelName = JsonEncodedText.Encode("channel"), NameName = JsonEncodedText.Encode("name"), TypeName = JsonEncodedText.Encode("type"),
        EventsName = JsonEncodedText.Encode("events"), ThrottleName = JsonEncodedText.Encode("throttle");

    private readonly InertiaPageWriter _owner;
    private Utf8JsonWriter _writer = null!;
    private Utf8JsonWriter? _jsonWriter;
    private Utf8JsonWriter? _htmlWriter;
    private InertiaRequest _request;
    private bool _isPartial;
    private bool _broadcast;
    private DevToolsCapture? _capture;
    private PropWorkMetrics? _metrics, _metricsRecorder;
    private bool _plan;
    private bool _localStore; // a cached prop's store answered at once while planning: its reads are not started early
    private CancellationToken _cancellationToken;
    private char[] _path = ArrayPool<char>.Shared.Rent(128);
    private int _pathLength;
    private int _arrayPathLength;
    private string? _rootKey; // the top-level key of the current path

    private List<string>? _mergeProps;
    private List<string>? _prependProps;
    private List<string>? _deepMergeProps;
    private List<string>? _matchPropsOn;
    private Uncommon? _uncommon;
    private List<(string Group, string Path)>? _deferredProps; // flat: few groups, written grouped in first-seen order
    private List<string>? _deferredGroups;
    private Dictionary<string, (ScrollMetadata Metadata, bool Reset)>? _scrollProps;
    private Dictionary<string, (string Prop, long? ExpiresAt)>? _onceProps;
    private List<(string Path, LiveSpec Spec)>? _liveProps; // kept across renders: cleared, not dropped
    private PropsPlanner? _planner;
    private readonly PendingStores _stores = new();
    private DeferredStores? _deferred;
    private IServiceProvider? _services;
    private HashSet<string>? _onlyTops; // the top-level segments of a long "only" list; kept across renders, cleared
    private HashSet<string>.AlternateLookup<ReadOnlySpan<char>> _onlyTopLookup;
    private ulong _onlyTopMask; // one bit per indexed segment's length and first character: most absent keys skip the lookup
    private bool _onlyIndexed;
    private SelectorIndex _onlyPaths, _exceptPaths;

    /// <summary>The fewest "only" selectors indexed by top-level segment. Measured: indexing 2 selectors costs 4% on small pages.</summary>
    internal const int OnlyIndexMinimum = 4;

    public PropsWriter(InertiaPageWriter owner) => _owner = owner;

    /// <summary>
    /// Whether this render met something the next one should plan for: a <see cref="InertiaProp.Parallel"/> prop (planned or not), or
    /// a cached prop whose store did not answer at once.
    /// </summary>
    public bool SawParallel { get; private set; }

    private ReadOnlySpan<char> Path => _path.AsSpan(0, _pathLength);

    /// <summary>
    /// Indexes the top-level segments of <paramref name="only"/> when it has <see cref="OnlyIndexMinimum"/> or more selectors, so an
    /// undotted top-level key is tested with one lookup instead of a scan of every selector. Call before <see cref="Begin"/>; it lasts
    /// until <see cref="Clear"/>. Returns whether the list was indexed.
    /// </summary>
    public bool IndexOnly(string[]? only)
    {
        if (only is not { Length: >= OnlyIndexMinimum }) return false;
        var tops = _onlyTops ??= new HashSet<string>(StringComparer.Ordinal);
        _onlyTopLookup = tops.GetAlternateLookup<ReadOnlySpan<char>>();
        var mask = 0UL;
        foreach (var filter in only)
        {
            var dot = filter.IndexOf('.');
            if (dot < 0)
            {
                if (tops.Add(filter)) mask |= TopBit(filter);
            }
            else if (_onlyTopLookup.Add(filter.AsSpan(0, dot)))
            {
                mask |= TopBit(filter.AsSpan(0, dot));
            }
        }

        _onlyTopMask = mask;
        _onlyIndexed = true;
        return true;
    }

    /// <summary>
    /// With an indexed "only" list: whether it names the undotted top-level <paramref name="key"/> or a path below it, the same answer
    /// as <see cref="MatchesAny"/> or <see cref="LeadsToAny"/> for that key.
    /// </summary>
    public bool OnlyNamesTop(ReadOnlySpan<char> key)
    {
        Debug.Assert(_onlyIndexed && !key.Contains('.'));
        return (_onlyTopMask & TopBit(key)) != 0 && _onlyTopLookup.Contains(key);
    }

    private static ulong TopBit(ReadOnlySpan<char> segment) => 1UL << ((segment.Length + (segment.IsEmpty ? 0 : segment[0] * 7)) & 63);

    /// <summary>
    /// Starts a render into <paramref name="buffer"/> and returns its JSON writer, kept for the next render with the same options. With
    /// <paramref name="plan"/> the walk starts the <see cref="InertiaProp.Parallel"/> loaders first.
    /// </summary>
    public Utf8JsonWriter Begin(IBufferWriter<byte> buffer, bool htmlSafe, InertiaRequest request, string component, bool plan, IServiceProvider services, CancellationToken cancellationToken, bool broadcast = false, DevToolsCapture? capture = null, DeferredStores? deferred = null)
    {
        var writer = htmlSafe
            ? _htmlWriter ??= new Utf8JsonWriter(buffer, _owner.HtmlPageWriterOptions)
            : _jsonWriter ??= new Utf8JsonWriter(buffer, _owner.JsonWriterOptions);
        writer.Reset(buffer);
        _writer = writer;
        if (_owner.Options.Props.ReuseCachedIntegerJson) _integerBuffer = buffer as PooledBufferWriter;
        _request = request;
        _services = services;
        _isPartial = string.Equals(request.PartialComponent, component, StringComparison.Ordinal);
        _broadcast = broadcast;
        _capture = capture;
        _deferred = deferred;
        _cancellationToken = cancellationToken;
        _plan = plan;
        _localStore = false;
        SawParallel = false;
        _pathLength = 0;
        _arrayPathLength = 0;
        return writer;
    }

    /// <summary>Starts the <c>inertia.props.*</c> recording of the next render, until <see cref="Clear"/>.</summary>
    public PropWorkMetrics StartMetrics(string? mount) => _metrics = (_metricsRecorder ??= new PropWorkMetrics(_owner.Metrics)).Start(mount);

    /// <summary>Drops everything the last render held (request headers, metadata, loaders), so a pooled instance retains no request data.</summary>
    public void Clear()
    {
        Sensitive = false;
        _request = default;
        _onlyIndexed = false;
        _onlyTopMask = 0;
        _onlyPaths.Clear();
        _exceptPaths.Clear();
        if (_onlyTops is { Count: > 256 }) _onlyTops = null;
        else _onlyTops?.Clear();
        _capture = null;
        _metrics = null;
        _services = null;
        _cancellationToken = default;
        _stores.End();
        _deferred = null;
        // Kept for the next render of this pooled writer: cleared, and dropped only when large.
        Reset(ref _mergeProps);
        Reset(ref _prependProps);
        Reset(ref _deepMergeProps);
        Reset(ref _matchPropsOn);
        _uncommon = null;
        _resolvedKeys = null;
        Held = null;
        _integerBuffer = null;
        if (_deferredGroups is { Capacity: > 64 }) _deferredGroups = null;
        if (_deferredProps is { Capacity: > 64 }) _deferredProps = null;
        else _deferredProps?.Clear();
        _scrollProps = null;
        if (_onceProps is { Count: > 64 }) _onceProps = null;
        else _onceProps?.Clear();
        _rootKey = null;
        if (_liveProps is { Capacity: > 64 }) _liveProps = null;
        else _liveProps?.Clear();
        _planner = null;
        if (_path.Length > MaxRetainedPath)
        {
            ArrayPool<char>.Shared.Return(_path);
            _path = ArrayPool<char>.Shared.Rent(128);
        }
    }

    private static void Reset(ref List<string>? list)
    {
        if (list is { Capacity: > 64 }) list = null;
        else list?.Clear();
    }

    // The current path as a string: the top-level key itself when the path is just that key.
    private string PathString() => _rootKey is { } key && _pathLength == key.Length ? key : new string(Path);

    // A property name; for a top-level prop while sizes are recorded, its value starts here.
    private void WriteName(string key)
    {
        _writer.WritePropertyName(key);
        if (_metrics is { } metrics && _writer.CurrentDepth == metrics.Depth) metrics.ValueStart = _writer.BytesCommitted + _writer.BytesPending;
    }

    // Whether a prop work hook at the current path is about a top-level prop the metrics observe.
    private bool MetricsAtTop => _metrics is { } metrics && _pathLength == metrics.TopLength;

    // Records why the prop at Path is left out.
    private void Skip(InertiaProp? prop, string reason)
    {
        _capture?.Skip(Path, prop, reason);
        if (MetricsAtTop) _metrics!.Skip(reason);
    }

    [System.Runtime.CompilerServices.AsyncMethodBuilder(typeof(System.Runtime.CompilerServices.PoolingAsyncValueTaskMethodBuilder))]
    public async ValueTask WritePropsAsync(List<PropEntry> props)
    {
        _stores.Begin(_owner.Caching.WriteSequence, _deferred); // before any lookup of this render
        if (_plan)
        {
            Plan(props);
        }

        if (_planner is null)
        {
            bool cancelled;
            try { await WriteEntriesAsync(props); }
            finally
            {
                cancelled = await _stores.DrainAsync();
                await FinishBulkLookupAsync();
            }

            if (cancelled) _cancellationToken.ThrowIfCancellationRequested(); // as an awaited store would have
            return;
        }

        try
        {
            await WriteEntriesAsync(props);
            await _planner.DrainAsync(cancel: false);
            if (await _stores.DrainAsync()) _cancellationToken.ThrowIfCancellationRequested(); // as an awaited store would have
        }
        catch (Exception ex)
        {
            // No loader outlives the render. The walk meets failures in protocol order, except a cancellation caused by a parallel
            // loader that failed further on: then that loader's failure (the first such, in protocol order) is the render's.
            await _planner.DrainAsync(cancel: true);
            if (ex is OperationCanceledException && _planner.Failed && !_cancellationToken.IsCancellationRequested)
            {
                _planner.FirstFailure()?.Throw();
            }

            throw;
        }
        finally
        {
            try
            {
                await _stores.DrainAsync(); // after a failure: before the planner's token goes with it
                await FinishBulkLookupAsync();
            }
            finally { _planner.Dispose(); }
        }
    }

    [System.Runtime.CompilerServices.AsyncMethodBuilder(typeof(System.Runtime.CompilerServices.PoolingAsyncValueTaskMethodBuilder))]
    private async ValueTask WriteEntriesAsync(List<PropEntry> props)
    {
        _writer.WriteStartObject();
        var metrics = _metrics;
        if (metrics is not null) metrics.Depth = metrics.SizeEnabled ? _writer.CurrentDepth : -1;
        for (var index = 0; index < props.Count; index++)
        {
            var entry = props[index];
            metrics?.Enter(entry.Key, entry.Value);
            // The errors prop when there are none: an Always prop holding an empty object, written without resolving it. A DevTools
            // capture records it on the full path.
            if (ReferenceEquals(entry.Value, InertiaPageWriter.NoErrors) && _capture is null)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                ThrowIfPlanFailed();
                WriteName(entry.Key);
                _writer.WriteStartObject();
                _writer.WriteEndObject();
            }
            else
            {
                await WriteEntryAsync(entry, parentWasResolved: false);
            }

            metrics?.Exit(_writer.BytesCommitted + _writer.BytesPending);
        }

        _writer.WriteEndObject();
    }

    // Finds the Parallel() props the walk will resolve, with the walk's own inclusion rules, and starts their loaders. Covers top-level
    // props and literal objects (their children keep partial filtering); props anywhere else resolve in turn.
    private void Plan(List<PropEntry> props)
    {
        try
        {
            foreach (var entry in props)
            {
                if (entry.Serializer is null) PlanEntry(entry.Key, entry.Value, entry.Type);
            }
        }
        catch
        {
            _planner?.Dispose(); // nothing was started yet
            throw;
        }

        StartBulkLookup();
        _planner?.Start();
    }

    private void PlanEntry(string key, object? value, Type declaredType, int depth = 0)
    {
        // Planning runs before the JSON writer can enforce depth. Bound this walk as well, including cyclic dictionaries.
        var maxDepth = _owner.SerializerOptions.MaxDepth;
        if (depth >= (maxDepth == 0 ? 64 : maxDepth))
            throw new JsonException("The prop graph contains a cycle or exceeds the configured maximum JSON depth.");
        var mark = Push(key);
        try
        {
            if (value is InertiaProp prop)
            {
                if (Sensitive) prop = ForSensitivePage(prop);
                SawParallel |= prop.IsParallel;
                if (prop.IsParallel || (prop.Caching is not null && !_localStore))
                {
                    var inclusion = Decide(prop, prop, declaredType, parentWasResolved: false);
                    if (inclusion == Inclusion.Resolved)
                    {
                        prop = ResolveKey(prop);
                        if (prop.IsParallel) PlanLoad(prop, key);
                        else PlanLookup(prop);
                    }
                    else if (inclusion == Inclusion.Excluded && !_localStore && IsLookedUpFirst(prop)) PlanLookup(ResolveKey(prop));
                }

                return;
            }

            // A lazy object's loader can start early; the dot keys below it are only known once it resolves, so they resolve in turn.
            if (value is InertiaPageWriter.LazyDotObject { Source.IsParallel: true } lazy)
            {
                SawParallel = true;
                if (Decide(null, value, declaredType, parentWasResolved: false) == Inclusion.Resolved)
                {
                    PlanLoad(ResolveKey(lazy.Source), key);
                }

                return;
            }

            if (value is not IEnumerable<KeyValuePair<string, object?>> || Decide(null, value, declaredType, parentWasResolved: false) != Inclusion.Resolved)
            {
                return;
            }

            switch (value)
            {
                case Dictionary<string, object?> dictionary:
                    foreach (var (childKey, child) in dictionary)
                    {
                        PlanEntry(childKey, child, typeof(object), depth + 1);
                    }

                    break;
                case IReadOnlyDictionary<string, object?> dictionary:
                    foreach (var (childKey, child) in dictionary)
                    {
                        PlanEntry(childKey, child, typeof(object), depth + 1);
                    }

                    break;
                case IDictionary<string, object?> dictionary:
                    foreach (var (childKey, child) in dictionary)
                    {
                        PlanEntry(childKey, child, typeof(object), depth + 1);
                    }

                    break;
            }
        }
        finally
        {
            _pathLength = mark;
        }
    }

    // A cached prop's loader only starts on a miss. A store that answers at once (the memory store) is asked here, and a hit plans
    // nothing: the walk finds it again and writes it without a loader. Another store's answer is awaited by the started task first.
    private void PlanLoad(InertiaProp prop, string key)
    {
        if (prop.Caching is { } caching)
        {
            var lookup = ReadPropAsync(caching);
            if (!lookup.IsCompletedSuccessfully)
            {
                Prefetch(prop, key, lookup.AsTask());
                return;
            }

            if (lookup.Result is not null)
            {
                return;
            }
        }

        Prefetch(prop, key, lookup: null);
    }

    // A cached prop that is not Parallel(): only its store read starts here, so a page's reads of a remote store travel together
    // instead of one round trip after another. Its loader still runs in turn, on a miss.
    private void PlanLookup(InertiaProp prop)
    {
        if (_owner.Caching.Store is IInertiaBulkPropStore)
        {
            var candidates = (_uncommon ??= new()).BulkCandidates ??= [];
            if (candidates.Count < MaxBulkCandidates)
            {
                candidates.Add(prop);
            }
            return; // Reads beyond the limit run when the writer reaches them.
        }

        var lookup = ReadPropAsync(prop.Caching!);
        if (lookup.IsCompleted)
        {
            _localStore = true;
            if (lookup.IsCompletedSuccessfully && lookup.Result is null)
                ((_uncommon ??= new()).Lookups ??= []).Add((prop, Task.FromResult<CachedProp?>(null)));
            return;
        }

        SawParallel = true; // keeps the component planning
        ((_uncommon ??= new()).Lookups ??= []).Add((prop, lookup.AsTask()));
    }

    private void StartBulkLookup()
    {
        if (_uncommon?.BulkCandidates is not { Count: > 1 } candidates) return;

        SawParallel = true;
        // Every prop in the local layer: nothing to await, so no task to cancel either.
        if (_owner.Caching.TryGetPropsLocally(candidates, _owner.Metrics, _owner.Options.Mount) is { } local)
        {
            _uncommon.BulkHits = Task.FromResult(local);
            return;
        }

        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_planner?.Token ?? _cancellationToken);
        _uncommon.BulkCancellation = cancellation;
        _uncommon.BulkHits = _owner.Caching.GetPropsAsync((IInertiaBulkPropStore)_owner.Caching.Store, candidates,
            _owner.Metrics, _owner.Options.Mount, cancellation.Token);
    }

    private async ValueTask FinishBulkLookupAsync()
    {
        if (_uncommon is not { BulkCancellation: { } cancellation, BulkHits: { } hits }) return;
        using (cancellation)
        {
            if (!hits.IsCompleted)
            {
                try { await cancellation.CancelAsync(); }
                catch (AggregateException) { /* A store's cancellation callback must not hide a render failure. */ }
            }

            Task lookup = hits; // Task<T> does not support SuppressThrowing.
            await lookup.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            _ = hits.Exception;
        }
    }

    private ValueTask<CachedProp?> ReadPropAsync(PropCaching caching) =>
        _owner.Caching.GetPropAsync(caching, _cancellationToken, _owner.Metrics, _owner.Options.Mount);

    // The read the plan started for this prop, or one made now.
    private ValueTask<CachedProp?> LookupAsync(InertiaProp prop)
    {
        if (_uncommon is { BulkHits: { } hits, BulkCandidates: { } candidates })
        {
            for (var index = 0; index < candidates.Count; index++)
            {
                var bit = 1UL << index;
                if ((_uncommon.BulkTaken & bit) != 0 || !ReferenceEquals(candidates[index], prop)) continue;
                // A prop instance can appear at several paths; use a planned lookup only as many times as it was selected.
                _uncommon.BulkTaken |= bit;
                return AtAsync(hits, index);
            }
        }
        if (_uncommon?.Lookups is { } lookups)
        {
            for (var i = 0; i < lookups.Count; i++)
            {
                if (ReferenceEquals(lookups[i].Prop, prop))
                {
                    var started = lookups[i].Lookup;
                    lookups.RemoveAt(i);
                    return new(started);
                }
            }
        }

        var lookup = ReadPropAsync(prop.Caching!);
        if (!lookup.IsCompleted)
        {
            SawParallel = _owner.Caching.SawPendingRead = true;
        }

        return lookup;

        static async ValueTask<CachedProp?> AtAsync(Task<CachedProp?[]> task, int index) => (await task)[index];
    }

    private void Prefetch(InertiaProp prop, string key, Task<CachedProp?>? lookup) =>
        (_planner ??= new PropsPlanner(_owner, _services!, _stores, _cancellationToken)).Add(prop, _pathLength == key.Length ? key : new string(Path), lookup);

    /// <summary>
    /// Writes sharedProps through liveProps, in protocol order, omitting empty ones. The shared keys are the first
    /// <paramref name="sharedCount"/> of <paramref name="entries"/> (0 when they are not exposed).
    /// </summary>
    public void WriteMetadata(List<PropEntry> entries, int sharedCount, bool defaultShares = false)
    {
        if (defaultShares && sharedCount > 0) WriteDefaultSharedKeys(entries, sharedCount);
        else WriteSharedKeys(entries, sharedCount);
        WriteList(MergePropsName, _mergeProps);
        WriteList(PrependPropsName, _prependProps);
        WriteList(DeepMergePropsName, _deepMergeProps);
        WriteList(MatchPropsOnName, _matchPropsOn);

        if (_deferredProps is { Count: > 0 } deferred)
        {
            _writer.WriteStartObject(DeferredPropsName);
            // Groups are few: collect them in first-seen order, then write each group's paths in one pass (props × groups).
            var groups = _deferredGroups ??= [];
            groups.Clear();
            foreach (var (group, _) in deferred)
            {
                if (!groups.Contains(group)) groups.Add(group); // string equality is ordinal
            }

            foreach (var group in groups)
            {
                _writer.WriteStartArray(group);
                foreach (var (other, path) in deferred)
                {
                    if (string.Equals(other, group, StringComparison.Ordinal)) _writer.WriteStringValue(path);
                }

                _writer.WriteEndArray();
            }

            _writer.WriteEndObject();
        }

        WriteList(RescuedPropsName, _uncommon?.Rescued);

        if (_scrollProps is not null)
        {
            _writer.WriteStartObject(ScrollPropsName);
            foreach (var (path, (metadata, reset)) in _scrollProps)
            {
                _writer.WriteStartObject(path);
                _writer.WriteString(PageNameName, metadata.PageName);
                WritePage(PreviousPageName, metadata.PreviousPage);
                WritePage(NextPageName, metadata.NextPage);
                WritePage(CurrentPageName, metadata.CurrentPage);
                _writer.WriteBoolean(ResetName, reset);
                _writer.WriteEndObject();
            }

            _writer.WriteEndObject();
        }

        if (_onceProps is { Count: > 0 })
        {
            _writer.WriteStartObject(OncePropsName);
            foreach (var (key, (prop, expiresAt)) in _onceProps)
            {
                _writer.WriteStartObject(key);
                _writer.WriteString(PropName, prop);
                if (expiresAt is { } ms)
                {
                    _writer.WriteNumber(ExpiresAtName, ms);
                }
                else
                {
                    _writer.WriteNull(ExpiresAtName);
                }

                _writer.WriteEndObject();
            }

            _writer.WriteEndObject();
        }

        if (_liveProps is { Count: > 0 })
        {
            WriteLiveProps(_liveProps);
        }
    }

    // {path: {listeners: [{channel: {name, type}, events}], throttle?}}: listeners grouped by channel key in declaration order, events
    // de-duplicated within a channel (HasLiveUpdates::addLiveListener).
    private void WriteLiveProps(List<(string Path, LiveSpec Spec)> liveProps)
    {
        _writer.WriteStartObject(LivePropsName);
        foreach (var (path, spec) in liveProps)
        {
            _writer.WriteStartObject(path);
            _writer.WriteStartArray(ListenersName);
            var listeners = spec.Listeners;
            for (var i = 0; i < listeners.Count; i++)
            {
                var channel = listeners[i].Channel;
                if (IndexOfChannel(listeners, i, channel) < i)
                {
                    continue; // written with the first listener on this channel
                }

                _writer.WriteStartObject();
                _writer.WriteStartObject(ChannelName);
                _writer.WriteString(NameName, channel.Name);
                _writer.WriteString(TypeName, channel.TypeName);
                _writer.WriteEndObject();
                _writer.WriteStartArray(EventsName);
                for (var j = i; j < listeners.Count; j++)
                {
                    if (listeners[j].Channel == channel && !HasEventBefore(listeners, i, j))
                    {
                        _writer.WriteStringValue(listeners[j].Event);
                    }
                }

                _writer.WriteEndArray();
                _writer.WriteEndObject();
            }

            _writer.WriteEndArray();
            if (spec.ThrottleMs is { } throttle)
            {
                _writer.WriteNumber(ThrottleName, throttle);
            }

            _writer.WriteEndObject();
        }

        _writer.WriteEndObject();

        // Lists are a handful of entries: scanning beats allocating a lookup per prop.
        static int IndexOfChannel(List<(LiveChannel Channel, string Event)> listeners, int end, LiveChannel channel)
        {
            for (var i = 0; i < end; i++)
            {
                if (listeners[i].Channel == channel) return i;
            }

            return end;
        }

        static bool HasEventBefore(List<(LiveChannel Channel, string Event)> listeners, int start, int index)
        {
            var (channel, name) = listeners[index];
            for (var i = start; i < index; i++)
            {
                if (listeners[i].Channel == channel && string.Equals(listeners[i].Event, name, StringComparison.Ordinal)) return true;
            }

            return false;
        }
    }

    // The shared keys are errors and the option shares: the same list on every render until Share() is called again, so it is encoded
    // once per writer encoder. The list is built by the same rules as WriteSharedKeys (a dotted key lists its top-level key, once).
    private void WriteDefaultSharedKeys(List<PropEntry> entries, int count)
    {
        var html = ReferenceEquals(_writer, _htmlWriter);
        var version = Volatile.Read(ref _owner.Options.SharedPropsVersion);
        var cached = html ? _owner.HtmlSharedKeys : _owner.JsonSharedKeys;
        if (cached is null || cached.Version != version)
        {
            var encoder = _writer.Options.Encoder;
            var keys = new List<JsonEncodedText>(count);
            for (var i = 0; i < count; i++)
            {
                var key = entries[i].Key;
                var top = key.IndexOf('.', StringComparison.Ordinal) is var dot and >= 0 ? key[..dot] : key;
                var listed = false;
                for (var j = 0; j < i && !listed; j++)
                {
                    var earlier = entries[j].Key;
                    listed = earlier.AsSpan(0, earlier.IndexOf('.', StringComparison.Ordinal) is var d and >= 0 ? d : earlier.Length).SequenceEqual(top);
                }

                if (!listed) keys.Add(JsonEncodedText.Encode(top, encoder));
            }

            cached = new InertiaPageWriter.SharedKeyList(version, [.. keys]);
            if (html) _owner.HtmlSharedKeys = cached;
            else _owner.JsonSharedKeys = cached;
        }

        _writer.WriteStartArray(SharedPropsName);
        foreach (var key in cached.Keys) _writer.WriteStringValue(key);
        _writer.WriteEndArray();
    }

    // Shared props come first in the entry list (they are set before page props, and an override keeps its position), so their keys
    // are listed in order without collecting them. A dotted key lists its top-level key, once.
    private void WriteSharedKeys(List<PropEntry> entries, int count)
    {
        if (count == 0)
        {
            return;
        }

        _writer.WriteStartArray(SharedPropsName);
        var dotted = false;
        for (var i = 0; i < count; i++)
        {
            var key = TopLevel(entries[i].Key, out var dot);
            if ((dotted || dot) && IsListedBefore(entries, i, key))
            {
                continue;
            }

            dotted |= dot;
            _writer.WriteStringValue(key);
        }

        _writer.WriteEndArray();

        static ReadOnlySpan<char> TopLevel(string key, out bool hasDot)
        {
            var dot = key.IndexOf('.', StringComparison.Ordinal);
            hasDot = dot >= 0;
            return hasDot ? key.AsSpan(0, dot) : key;
        }

        static bool IsListedBefore(List<PropEntry> entries, int index, ReadOnlySpan<char> key)
        {
            for (var i = 0; i < index; i++)
            {
                if (TopLevel(entries[i].Key, out _).SequenceEqual(key))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // Member serializers do not resolve loaders; keep them out of the asynchronous loader's state.
    private ValueTask WriteEntryAsync(PropEntry entry, bool parentWasResolved)
    {
        if (entry.Serializer is null) return WriteEntryAsync(entry.Key, -1, entry.Value, entry.Type, parentWasResolved);
        var mark = Push(entry.Key);
        try
        {
            _cancellationToken.ThrowIfCancellationRequested();
            ThrowIfPlanFailed();
            if (Decide(null, entry.Value, entry.Type, parentWasResolved, entry.Serializer) == Inclusion.Filtered)
            {
                RecordFiltered(null);
                return default;
            }
            _capture?.RecordProp(Path, null, _request);
            WriteName(entry.Key);
            JsonSerializer.Serialize(_writer, entry.Value, entry.Serializer);
            return default;
        }
        finally
        {
            _pathLength = mark;
        }
    }

    // Plain values (strings, numbers, POCOs that cannot hold props) are written here without the two async state machines below; this is
    // what WriteEntryCoreAsync and WriteValueAsync do for them. Anything that can resolve, hold props or needs its own writer goes there.
    private ValueTask WriteEntryAsync(string? key, int index, object? prop, Type declaredType, bool parentWasResolved)
    {
        if (prop is null or InertiaProp or JsonElement or JsonNode or InertiaPageWriter.LazyDotObject or InertiaPageWriter.PropertyValue)
        {
            return WriteEntryCoreAsync(key, index, prop, declaredType, parentWasResolved);
        }

        var (info, containsProps) = _owner.TypeEntry(declaredType == typeof(object) ? prop.GetType() : declaredType);
        // An object whose prop-capable members hold plain values is serialized whole, unless its children still filter (partial reload).
        if (containsProps && !(info.Kind == JsonTypeInfoKind.Object && (!_isPartial || parentWasResolved) && _owner.HoldsNoProps(prop, info)))
        {
            return WriteEntryCoreAsync(key, index, prop, declaredType, parentWasResolved);
        }

        // Nothing reads the path of a plain value outside a partial reload or a DevTools capture: Decide includes it as is.
        if (!_isPartial && _capture is null)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            ThrowIfPlanFailed();
            if (key is not null) WriteName(key);
            WritePlain(prop, info);
            return default;
        }

        var mark = key is null ? Push(index) : Push(key);
        try
        {
            _cancellationToken.ThrowIfCancellationRequested();
            ThrowIfPlanFailed();
            if (Decide(null, prop, declaredType, parentWasResolved) == Inclusion.Filtered)
            {
                RecordFiltered(null);
                return default;
            }
            _capture?.RecordProp(Path, null, _request);
            if (key is not null) WriteName(key);
            WritePlain(prop, info);
            return default;
        }
        finally
        {
            _pathLength = mark;
        }
    }

    // resolveProps loop body for one key (or array index).
    [System.Runtime.CompilerServices.AsyncMethodBuilder(typeof(System.Runtime.CompilerServices.PoolingAsyncValueTaskMethodBuilder))]
    private async ValueTask WriteEntryCoreAsync(string? key, int index, object? prop, Type declaredType, bool parentWasResolved)
    {
        var mark = key is null ? Push(index) : Push(key);
        var arrayMark = _arrayPathLength;
        try
        {
            _cancellationToken.ThrowIfCancellationRequested();
            ThrowIfPlanFailed();
            var p = prop as InertiaProp;
            if (Sensitive && p is not null) p = ForSensitivePage(p);
            SawParallel |= p is { IsParallel: true };
            var inclusion = Decide(p, prop, declaredType, parentWasResolved);
            if (inclusion == Inclusion.Filtered)
            {
                RecordFiltered(p);
                return;
            }

            _capture?.RecordProp(Path, p ?? (prop as InertiaPageWriter.LazyDotObject)?.Source, _request);

            // Before any loader runs, so excluded and rescued live props keep their listeners (deviation 13).
            if (p?.LiveSpec is not null)
            {
                CollectLive(p, parentWasResolved);
            }

            var onlyCached = inclusion == Inclusion.Excluded && IsLookedUpFirst(p!);
            if (inclusion == Inclusion.Excluded && !onlyCached)
            {
                CollectExcludedMetadata(p!);
                if (key is null) _writer.WriteNullValue();
                return;
            }

            var value = prop;
            var type = declaredType;
            if (p is not null)
            {
                // A cached prop is written by WriteCachedAsync. It shares this await rather than adding one: every entry pays for the
                // walk's await sites, cached or not.
                bool resolved;
                (resolved, value) = await (p.Caching is null ? ResolveAsync(p) : WriteCachedAsync(key, p, parentWasResolved, onlyCached));
                if (!resolved)
                {
                    if (onlyCached) CollectExcludedMetadata(p); // no cached value: deferred after all
                    if (key is null) _writer.WriteNullValue();
                    return;
                }

                if (p.Caching is not null)
                {
                    return;
                }

                // A loader returned a prop: unwrap it once so it takes part in exclusion and metadata.
                if (value is InertiaProp inner)
                {
                    p = Sensitive ? ForSensitivePage(inner) : inner;
                    _capture?.RecordProp(Path, p, _request);
                    if (p.LiveSpec is not null)
                    {
                        CollectLive(p, parentWasResolved);
                    }

                    if (!_broadcast && !_isPartial && IsExcludedFromInitialResponse(p))
                    {
                        CollectExcludedMetadata(p);
                        if (key is null) _writer.WriteNullValue();
                        return;
                    }

                    (resolved, value) = await (p.Caching is null ? ResolveAsync(p) : WriteCachedAsync(key, p, parentWasResolved));
                    if (!resolved)
                    {
                        if (key is null) _writer.WriteNullValue();
                        return;
                    }

                    if (p.Caching is not null)
                    {
                        return;
                    }
                }

                type = p.ValueType;
                if (_isPartial && !parentWasResolved && !p.IsAlways && _request.Except is { } except
                    && _exceptPaths.LeadsTo(except, Path) && IsArray(value, type))
                {
                    Skip(p, "except");
                    return;
                }
                if (_isPartial && _arrayPathLength == 0 && IsArray(value, type)) _arrayPathLength = _pathLength;
                CollectMetadata(p, value);
                if (p.SkipsUnchanged && key is not null && CanHold(p) && TryWriteHeldValue(key, p, value, type)) return;
            }

            if (key is not null)
            {
                WriteName(key);
            }

            // Only literal objects (dictionaries, POCOs and lists given directly) keep filtering their children.
            await WriteValueAsync(value, type, parentWasResolved || p is not null);
        }
        finally
        {
            _pathLength = mark;
            _arrayPathLength = arrayMark;
        }
    }

    // A cached prop: a hit is written without its loader (a stale one is refreshed after the response); a miss resolves, is stored, and
    // is written the same way. Resolved (and written) unless its loader failed and was rescued. The caller restores the path marks.
    // With onlyCached a miss runs nothing: the prop stays deferred.
    private async ValueTask<(bool Resolved, object? Value)> WriteCachedAsync(string? key, InertiaProp prop, bool parentWasResolved, bool onlyCached = false)
    {
        prop = ResolveKey(prop);
        var caching = prop.Caching!;
        CachedProp? hit = null;
        var lookupStarted = _metrics is { DurationEnabled: true } ? Stopwatch.GetTimestamp() : 0;
        if (_planner?.IsPlanned(prop) != true)
        {
            hit = await LookupAsync(prop);
            if (hit is null && _stores.TryGetSettled(caching.StoreKey, out var settled)) hit = settled;
        }
        if (hit is null && onlyCached) return (false, null);
        if (hit is null)
        {
            lookupStarted = 0; // the loader is timed instead
            var (resolved, value) = await ResolveAsync(prop, cached: true);
            if (!resolved)
            {
                _capture?.Cache(Path, PropSource.Loader, stale: false);
                _metrics?.Cache(PropSource.Loader, stale: false);
                return (false, null);
            }

            hit = (CachedProp)value!;
        }

        _capture?.Cache(Path, hit.Value.Source, hit.Value.IsStale);
        if (_metrics is { } metrics)
        {
            metrics.Cache(hit.Value.Source, hit.Value.IsStale);
            if (lookupStarted != 0) metrics.Time(Stopwatch.GetElapsedTime(lookupStarted));
        }
        hit = _stores.Settle(caching.StoreKey, hit.Value);
        WriteCached(key, prop, hit.Value, parentWasResolved);
        return (true, null);
    }

    // The paging metadata a scroll prop's cache entry keeps.
    internal static ScrollMetadata? ScrollOf(InertiaProp prop, object? value) =>
        prop.ScrollWrapper is null ? null : prop.ScrollMetadata ?? (value as IProvidesScrollMetadata)?.GetScrollMetadata();

    // Writes a cached prop's JSON with the same partial-reload rules as a resolved value (see WriteEntryAsync).
    private void WriteCached(string? key, InertiaProp prop, CachedProp cached, bool parentWasResolved)
    {
        if (_isPartial && !parentWasResolved && !prop.IsAlways && _request.Except is { } except && _exceptPaths.LeadsTo(except, Path) && cached.IsArray)
        {
            Skip(prop, "except");
            return;
        }
        ConsiderRefresh(prop, cached);
        if (_isPartial && _arrayPathLength == 0 && cached.IsArray) _arrayPathLength = _pathLength;
        CollectMetadata(prop, cached.Scroll);
        if (prop.SkipsUnchanged && key is not null && CanHold(prop))
        {
            WriteHeld(key, prop, cached.Json.Span, _owner.CachedFingerprint(cached));
            return;
        }

        if (key is not null)
        {
            WriteName(key);
        }

        if (_owner.PreserveBigIntegers || _owner.Options.PreserveBigIntegers)
        {
            WriteCachedIntegers(cached);
        }
        else _writer.WriteRawValue(cached.Json.Span, skipInputValidation: true);
    }

    /// <summary>
    /// After a walk that met stale cached props: the first request to read a stale value refreshes it once its response has been sent;
    /// the others serve it meanwhile.
    /// </summary>
    public void ScheduleRefreshes(HttpContext httpContext)
    {
        if (_uncommon?.ServedStale == true) httpContext.Inertia().OutputCacheBypass = "stale-prop";
        if (_uncommon?.Refreshes is { } refreshes && refreshes.Claim())
        {
            refreshes.Scopes = httpContext.RequestServices.GetRequiredService<IServiceScopeFactory>();
            httpContext.Response.OnCompleted(static state =>
            {
                var pending = (PropRefreshes)state;
                pending.Schedule();
                return Task.CompletedTask;
            }, refreshes);
        }
    }

    private void ConsiderRefresh(InertiaProp prop, in CachedProp cached)
    {
        // A competing request may already own the refresh, but our response is still stale.
        if (cached.IsStale) (_uncommon ??= new()).ServedStale = true;
        else if (prop.Refresh is not { } settings || !settings.Due(prop.Caching!, cached.FreshUntil, _owner.TimeProvider)) return;
        if (_owner.Caching.IsRefreshing(prop.Caching!.StoreKey)) return;
        ((_uncommon ??= new()).Refreshes ??= new PropRefreshes(_owner)).Add(prop, Path, cached);
    }

    // What few renders need, behind one field: every render allocates this writer.
    private sealed class Uncommon
    {
        public List<string>? Rescued;

        public PropRefreshes? Refreshes;
        public bool ServedStale;

        public List<(InertiaProp Prop, Task<CachedProp?> Lookup)>? Lookups; // store reads the plan started, until the walk takes them
        public List<InertiaProp>? BulkCandidates;
        public Task<CachedProp?[]>? BulkHits;
        public ulong BulkTaken;
        public CancellationTokenSource? BulkCancellation;
    }

    [System.Runtime.CompilerServices.AsyncMethodBuilder(typeof(System.Runtime.CompilerServices.PoolingAsyncValueTaskMethodBuilder))]
    private async ValueTask WriteValueAsync(object? value, Type declaredType, bool parentWasResolved)
    {
        switch (value)
        {
            case InertiaPageWriter.PropertyValue member:
                JsonSerializer.Serialize(_writer, member.Value, member.TypeInfo);
                return;
            case null:
                _writer.WriteNullValue();
                return;
            case InertiaProp:
                throw new InvalidOperationException($"The prop at '{new string(Path)}' resolved to an InertiaProp more than once.");
            case JsonElement element:
                _owner.WriteElement(_writer, element);
                return;
            case JsonNode node:
                _owner.WriteNode(_writer, node);
                return;
            case InertiaPageWriter.LazyDotObject lazy:
                await WriteLazyDotAsync(lazy, parentWasResolved);
                return;
            case Dictionary<string, object?> dictionary: // InertiaProps: struct enumerator, no boxing
                await WriteObjectAsync(dictionary, parentWasResolved);
                return;
            case IReadOnlyDictionary<string, object?> dictionary:
                await WriteObjectAsync(dictionary, parentWasResolved);
                return;
            case IDictionary<string, object?> dictionary:
                await WriteObjectAsync(dictionary, parentWasResolved);
                return;
        }

        var type = declaredType == typeof(object) ? value.GetType() : declaredType;
        var (info, containsProps) = _owner.TypeEntry(type);
        if (containsProps)
        {
            if (info.Kind == JsonTypeInfoKind.Object)
            {
                var contract = _owner.ObjectContract(value, info);
                await WriteObjectAsync(value, contract.Info, parentWasResolved, contract.Discriminator, contract.DiscriminatorName);
                return;
            }

            if (info.Kind == JsonTypeInfoKind.Dictionary && value is IDictionary dictionary)
            {
                await WriteDictionaryAsync(dictionary, info, parentWasResolved);
                return;
            }

            if (info.Kind == JsonTypeInfoKind.Enumerable && value is IEnumerable items)
            {
                // A list whose items hold no props right now is written in one call: the bytes each item's own call would write.
                if (_capture is null && value is IList list && ItemsHoldNoProps(list, info))
                {
                    WritePlain(value, info);
                    return;
                }

                await WriteArrayAsync(items, info.ElementType ?? typeof(object), parentWasResolved);
                return;
            }
        }

        WritePlain(value, info);
    }

    // Whether WriteArrayAsync would serialize every item whole (WriteEntryAsync's HoldsNoProps test) with the converter the list's own
    // contract uses for it: items of one declared object type, no collection-level number handling and no reference preservation.
    private bool ItemsHoldNoProps(IList items, JsonTypeInfo info)
    {
        if (info.ElementType is not { } elementType || elementType == typeof(object) || info.NumberHandling is not null
            || info.Options.ReferenceHandler is not null) return false;
        var element = _owner.TypeEntry(elementType).Info;
        if (element.Kind != JsonTypeInfoKind.Object || element.PolymorphismOptions is not null) return false;
        var slots = _owner.PropSlots(element);
        foreach (var item in items)
        {
            if (item is not null && !_owner.HoldsNoProps(item, slots)) return false;
        }

        return true;
    }

    // The built-in converters, read once: the JsonMetadataServices properties are not free.
    // Concurrent first access can return distinct instances of the built-in string converter.
    private static readonly Type StringConverterType = JsonMetadataServices.StringConverter.GetType();
    private static readonly System.Text.Json.Serialization.JsonConverter
        Int32Converter = JsonMetadataServices.Int32Converter, Int64Converter = JsonMetadataServices.Int64Converter,
        BooleanConverter = JsonMetadataServices.BooleanConverter, DoubleConverter = JsonMetadataServices.DoubleConverter,
        DecimalConverter = JsonMetadataServices.DecimalConverter, DateTimeOffsetConverter = JsonMetadataServices.DateTimeOffsetConverter,
        DateTimeConverter = JsonMetadataServices.DateTimeConverter, GuidConverter = JsonMetadataServices.GuidConverter;

    // Keep a UTF-16 pair together even when its high surrogate ends a segment.
    internal static void WriteLargeText(Utf8JsonWriter writer, ReadOnlySpan<char> text)
    {
        const int segment = 16 * 1024;
        while (text.Length > segment)
        {
            var length = char.IsSurrogatePair(text[segment - 1], text[segment]) ? segment - 1 : segment;
            writer.WriteStringValueSegment(text[..length], isFinalSegment: false);
            text = text[length..];
        }

        writer.WriteStringValueSegment(text, isFinalSegment: true);
    }

    // Strings, integers and booleans that the built-in converters write (no custom converter, numbers not written as strings) go to the
    // writer directly: the same bytes, without Serialize's object dispatch and the flush it ends with.
    private void WritePlain(object value, JsonTypeInfo info)
    {
        // The serializer rejects any value at the depth limit (a writer only checks depth when it opens a container): keep its error.
        if (_writer.CurrentDepth >= (info.Options.MaxDepth == 0 ? 64 : info.Options.MaxDepth))
        {
            JsonSerializer.Serialize(_writer, value, info);
            return;
        }

        // The commonest leaves are tested by exact type first: one type comparison each instead of a chain of type tests.
        var type = value.GetType();
        var converter = info.Converter;
        if (type == typeof(string))
        {
            if (converter.GetType() == StringConverterType)
            {
                var text = Unsafe.As<string>(value);
                if (text.Length > 256 * 1024 && _owner.Options.SegmentLargeStrings)
                {
                    WriteLargeText(_writer, text);
                    return;
                }
                _writer.WriteStringValue(text);
                return;
            }
        }
        else if (type == typeof(int))
        {
            if (ReferenceEquals(converter, Int32Converter) && NumbersAsNumbers(info))
            {
                _writer.WriteNumberValue((int)value);
                return;
            }
        }
        else if (type == typeof(bool))
        {
            if (ReferenceEquals(converter, BooleanConverter))
            {
                _writer.WriteBooleanValue((bool)value);
                return;
            }
        }
        else
        {
            switch (value)
            {
                case long number when ReferenceEquals(converter, Int64Converter) && NumbersAsNumbers(info):
                    _writer.WriteNumberValue(number);
                    return;
                case double number when double.IsFinite(number) && ReferenceEquals(converter, DoubleConverter) && NumbersAsNumbers(info):
                    _writer.WriteNumberValue(number);
                    return;
                case decimal number when ReferenceEquals(converter, DecimalConverter) && NumbersAsNumbers(info):
                    _writer.WriteNumberValue(number);
                    return;
                case DateTimeOffset date when ReferenceEquals(converter, DateTimeOffsetConverter):
                    _writer.WriteStringValue(date);
                    return;
                case DateTime date when ReferenceEquals(converter, DateTimeConverter):
                    _writer.WriteStringValue(date);
                    return;
                case Guid guid when ReferenceEquals(converter, GuidConverter):
                    _writer.WriteStringValue(guid);
                    return;
            }
        }

        JsonSerializer.Serialize(_writer, value, info);
    }

    private static bool NumbersAsNumbers(JsonTypeInfo info) =>
        ((info.NumberHandling ?? info.Options.NumberHandling) & System.Text.Json.Serialization.JsonNumberHandling.WriteAsString) == 0;

    private async ValueTask WriteLazyDotAsync(InertiaPageWriter.LazyDotObject lazy, bool parentWasResolved)
    {
        // Deviation 7: resolve only after inclusion, keeping cache ownership and live listeners on the parent.
        if (lazy.Source.LiveSpec is not null) CollectLive(lazy.Source, parentWasResolved);
        var sourceProp = ResolveKey(lazy.Source);
        if (sourceProp.Caching is { } caching)
        {
            CachedProp? hit = null;
            if (_planner?.IsPlanned(sourceProp) != true)
            {
                hit = await ReadPropAsync(caching);
                if (hit is null && _stores.TryGetSettled(caching.StoreKey, out var settled)) hit = settled;
            }
            if (hit is null)
            {
                var (_, loaded) = await ResolveAsync(sourceProp, cached: true);
                hit = (CachedProp)loaded!;
            }

            _capture?.Cache(Path, hit.Value.Source, hit.Value.IsStale);
            _metrics?.Cache(hit.Value.Source, hit.Value.IsStale);
            hit = _stores.Settle(caching.StoreKey, hit.Value);
            ConsiderRefresh(sourceProp, hit.Value);

            using var document = JsonDocument.Parse(hit.Value.Json);
            var filter = _isPartial && !parentWasResolved && !_broadcast && _arrayPathLength == 0;
            await WriteObjectAsync(lazy.ApplyCached(document.RootElement, filter ? IncludeCachedChild : null), parentWasResolved);
        }
        else
        {
            var (_, source) = await ResolveAsync(sourceProp);
            await WriteObjectAsync(lazy.Apply(source), parentWasResolved);
        }
    }

    private bool IncludeCachedChild(string key)
    {
        var mark = Push(key);
        try
        {
            if (PathMatchesPartialRequest(out _)) return true;
            RecordFiltered(null);
            return false;
        }
        finally { _pathLength = mark; }
    }

    [System.Runtime.CompilerServices.AsyncMethodBuilder(typeof(System.Runtime.CompilerServices.PoolingAsyncValueTaskMethodBuilder))]
    private async ValueTask WriteObjectAsync(IEnumerable<KeyValuePair<string, object?>> entries, bool parentWasResolved)
    {
        _writer.WriteStartObject();
        foreach (var (key, value) in entries)
        {
            await WriteEntryAsync(key, -1, value, typeof(object), parentWasResolved);
        }

        _writer.WriteEndObject();
    }

    [System.Runtime.CompilerServices.AsyncMethodBuilder(typeof(System.Runtime.CompilerServices.PoolingAsyncValueTaskMethodBuilder))]
    private async ValueTask WriteObjectAsync(Dictionary<string, object?> entries, bool parentWasResolved)
    {
        _writer.WriteStartObject();
        foreach (var (key, value) in entries)
        {
            await WriteEntryAsync(key, -1, value, typeof(object), parentWasResolved);
        }

        _writer.WriteEndObject();
    }

    [System.Runtime.CompilerServices.AsyncMethodBuilder(typeof(System.Runtime.CompilerServices.PoolingAsyncValueTaskMethodBuilder))]
    private async ValueTask WriteObjectAsync(object value, JsonTypeInfo info, bool parentWasResolved, object? discriminator, string? discriminatorName)
    {
        info.OnSerializing?.Invoke(value);
        _writer.WriteStartObject();
        if (discriminator is string text) _writer.WriteString(discriminatorName!, text);
        else if (discriminator is int number) _writer.WriteNumber(discriminatorName!, number);
        var entries = _owner.RentObjectEntries(value, info, out var count);
        try
        {
            for (var i = 0; i < count; i++)
            {
                await WriteEntryAsync(entries[i], parentWasResolved);
            }
        }
        finally
        {
            InertiaPageWriter.ReturnObjectEntries(entries, count);
        }

        _writer.WriteEndObject();
        info.OnSerialized?.Invoke(value);
    }

    // A typed dictionary (Dictionary<TKey, TValue>) whose values can hold props: keyed like System.Text.Json, walked like an object.
    [System.Runtime.CompilerServices.AsyncMethodBuilder(typeof(System.Runtime.CompilerServices.PoolingAsyncValueTaskMethodBuilder))]
    private async ValueTask WriteDictionaryAsync(IDictionary dictionary, JsonTypeInfo info, bool parentWasResolved)
    {
        var keys = _owner.DictionaryKeys(dictionary, info);
        var valueType = info.ElementType ?? typeof(object);
        _writer.WriteStartObject();
        var i = 0;
        foreach (DictionaryEntry entry in dictionary)
        {
            await WriteEntryAsync(keys[i++], -1, entry.Value, valueType, parentWasResolved);
        }

        _writer.WriteEndObject();
    }

    [System.Runtime.CompilerServices.AsyncMethodBuilder(typeof(System.Runtime.CompilerServices.PoolingAsyncValueTaskMethodBuilder))]
    private async ValueTask WriteArrayAsync(IEnumerable items, Type elementType, bool parentWasResolved)
    {
        var previous = _arrayPathLength;
        if (_isPartial && _arrayPathLength == 0) _arrayPathLength = _pathLength;
        try
        {
            _writer.WriteStartArray();
            var index = 0;
            foreach (var item in items)
            {
                await WriteEntryAsync(null, index++, item, elementType, parentWasResolved || _isPartial);
            }
            _writer.WriteEndArray();
        }
        finally
        {
            _arrayPathLength = previous;
        }
    }

    // Timed only while DevTools records the request or a tracer listens, so an ordinary render keeps the untimed path.
    private ValueTask<(bool Resolved, object? Value)> ResolveAsync(InertiaProp prop, bool cached = false)
    {
        if (_metrics is { } metrics)
        {
            if (!cached && prop.HasLoader) metrics.Loader();
            if (metrics.DurationEnabled) return ResolveTimedAsync(prop, cached);
        }

        return _capture is null && !InertiaDiagnostics.ActivitySource.HasListeners() ? ResolveUntimedAsync(prop, cached) : ResolveTimedAsync(prop, cached);
    }

    private async ValueTask<(bool Resolved, object? Value)> ResolveTimedAsync(InertiaProp prop, bool cached)
    {
        // A parallel loader ran in the planner, which timed it (and traced it) itself; the walk only waited for it.
        var planned = _planner?.IsPlanned(prop) == true;
        using var activity = planned ? null : InertiaDiagnostics.ActivitySource.StartActivity("inertia.prop");
        activity?.SetTag("inertia.prop", new string(Path));
        var started = Stopwatch.GetTimestamp();
        try
        {
            return await ResolveUntimedAsync(prop, cached);
        }
        finally
        {
            if (_capture is not null || _metrics is { DurationEnabled: true })
            {
                var elapsed = planned ? _planner!.Elapsed(prop) : Stopwatch.GetElapsedTime(started);
                if (_capture is not null)
                {
                    if (!cached && prop.HasLoader) _capture.Loaded(Path);
                    _capture.RecordDuration(Path, elapsed);
                }

                if (_metrics is { DurationEnabled: true } metrics) metrics.Time(elapsed);
            }
        }
    }

    // A loader that completes at once, outside the planner and without Rescue(), needs no state machine here.
    private ValueTask<(bool Resolved, object? Value)> ResolveUntimedAsync(InertiaProp prop, bool cached)
    {
        if (cached || _planner is not null || prop.ShouldRescue) return ResolveUntimedCoreAsync(prop, cached);
        _cancellationToken.ThrowIfCancellationRequested();
        ValueTask<object?> pending;
        try { pending = prop.ResolveAsync(_services, _cancellationToken); }
        catch (MissingPropServiceException ex) { throw MissingService(ex); }
        return pending.IsCompletedSuccessfully ? new((true, pending.Result)) : AwaitResolvedAsync(pending);
    }

    [System.Runtime.CompilerServices.AsyncMethodBuilder(typeof(System.Runtime.CompilerServices.PoolingAsyncValueTaskMethodBuilder<>))]
    private async ValueTask<(bool Resolved, object? Value)> AwaitResolvedAsync(ValueTask<object?> pending)
    {
        try { return (true, await pending); }
        catch (MissingPropServiceException ex) { throw MissingService(ex); }
    }

    private InvalidOperationException MissingService(MissingPropServiceException ex) =>
        new($"The prop '{new string(Path)}' loads with {ex.ServiceType}, which is not registered.", ex);

    [System.Runtime.CompilerServices.AsyncMethodBuilder(typeof(System.Runtime.CompilerServices.PoolingAsyncValueTaskMethodBuilder<>))]
    private async ValueTask<(bool Resolved, object? Value)> ResolveUntimedCoreAsync(InertiaProp prop, bool cached)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var cancellationToken = _planner?.Token ?? _cancellationToken;
            var value = await (_planner is not null && _planner.TryTake(prop, out var started)
                ? new ValueTask<object?>(started)
                : cached ? _owner.LoadCachedPropAsync(prop, _services, _stores, cancellationToken) : prop.ResolveAsync(_services, cancellationToken));
            return value is InertiaPageWriter.RescuedCachedProp rescued ? Rescue(rescued.Exception) : (true, value);
        }
        catch (MissingPropServiceException ex)
        {
            throw new InvalidOperationException($"The prop '{new string(Path)}' loads with {ex.ServiceType}, which is not registered.", ex);
        }
        catch (Exception ex) when (!cached && prop.ShouldRescue
            && !(ex is OperationCanceledException && (_cancellationToken.IsCancellationRequested || _planner is { Failed: true })))
        {
            return Rescue(ex);
        }
    }

    private (bool Resolved, object? Value) Rescue(Exception exception)
    {
        Skip(null, "rescued");
        var path = new string(Path);
        if (Sensitive) LogSensitiveRescue(_owner.Logger);
        else LogRescued(_owner.Logger, exception, path);
        ((_uncommon ??= new()).Rescued ??= []).Add(path);
        _owner.Metrics.RecordRescued();
        return (false, null);
    }

    // A parallel loader failed: the render fails, so stop walking (WritePropsAsync reports that loader's failure).
    private void ThrowIfPlanFailed()
    {
        if (_planner is { Failed: true })
        {
            throw new OperationCanceledException("A parallel prop loader failed.");
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "A sensitive Inertia prop failed to resolve and was rescued.")]
    private static partial void LogSensitiveRescue(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Inertia prop '{Path}' failed to resolve and was rescued.")]
    private static partial void LogRescued(ILogger logger, Exception exception, string path);

    private enum Inclusion
    {
        /// <summary>Not part of this response (partial reload filtering): nothing is written.</summary>
        Filtered,

        /// <summary>Left out of the initial response (optional, deferred, or a once prop the client has): only its metadata is written.</summary>
        Excluded,

        /// <summary>Resolved and written.</summary>
        Resolved,
    }

    // Whether the prop (or plain value) at Path is part of this response, decided before any loader runs and without side effects,
    // so the parallel planner and the writer agree on which loaders run.
    private Inclusion Decide(InertiaProp? p, object? prop, Type declaredType, bool parentWasResolved, JsonTypeInfo? serializer = null)
    {
        if (_broadcast) return Inclusion.Resolved;
        // Always props and the children of resolved values bypass partial filtering.
        if (_isPartial && !parentWasResolved && p is not { IsAlways: true })
        {
            if (!PathMatchesPartialRequest(out var excludesDescendant))
            {
                return Inclusion.Filtered;
            }

            if (excludesDescendant
                && (serializer is not null ? serializer.Kind == JsonTypeInfoKind.Enumerable : IsArray(prop, declaredType)))
            {
                return Inclusion.Filtered;
            }
        }

        return p is not null && !_isPartial && IsExcludedFromInitialResponse(p) ? Inclusion.Excluded : Inclusion.Resolved;
    }

    private void RecordFiltered(InertiaProp? prop)
    {
        if (_capture is null && !MetricsAtTop) return;
        Skip(prop, _request.Except is { } except && (MatchesAny(except, Path) || LeadsToAny(except, Path)) ? "except" : "only");
    }

    // Optional and deferred props are never part of the initial response, nor are once props an Inertia client already has.
    private bool IsExcludedFromInitialResponse(InertiaProp prop) =>
        prop.Load != PropLoad.Eager || (_request.IsInertia && WasAlreadyLoadedByClient(prop));

    // A deferred prop that is sent now if its value is cached: looked up before it is left out.
    private bool IsLookedUpFirst(InertiaProp prop) => prop is { IsSentWhenCached: true, Load: PropLoad.Deferred, Caching: not null } && !WasAlreadyLoadedByClient(prop);

    /// <summary>The once keys a deferred request excludes after receiving this page.</summary>
    public string? EarlyOnceKeys => _onceProps is { Count: > 0 } ? string.Join(',', _onceProps.Keys) : null;

    /// <summary>The deferred props of this render, one comma-separated list per group as the client requests them; null without any.</summary>
    public List<string>? DeferredGroups()
    {
        if (_deferredProps is not { Count: > 0 } deferred) return null;
        return [.. deferred.GroupBy(p => p.Group, StringComparer.Ordinal).Select(g => string.Join(',', g.Select(p => p.Path)))];
    }

    // Props left out of the initial response still report their metadata.
    private void CollectExcludedMetadata(InertiaProp prop)
    {
        var loaded = WasAlreadyLoadedByClient(prop);
        if (_capture is not null || MetricsAtTop)
            Skip(prop, loaded ? "once" : prop.Load == PropLoad.Deferred ? "deferred" : "optional");
        if (prop.Load == PropLoad.Eager)
        {
            CollectOnce(prop);
            return;
        }

        if (prop.Load == PropLoad.Deferred && !loaded)
        {
            (_deferredProps ??= []).Add((prop.Group, PathString()));
        }

        if (prop.IsMerge)
        {
            CollectMergeable(prop);
        }

        CollectOnce(prop);
    }

    private bool WasAlreadyLoadedByClient(InertiaProp prop)
    {
        if (!prop.IsOnce || prop.OnceFresh || _request.ExceptOnceProps is not { } loaded)
        {
            return false;
        }

        return prop.OnceKey is null ? Contains(loaded, Path) : Contains(loaded, prop.OnceKey);
    }

    private void CollectMetadata(InertiaProp prop, object? value)
    {
        if (_broadcast) return;
        if (prop.IsMerge)
        {
            CollectMergeable(prop);
        }

        if (prop.ScrollWrapper is not null)
        {
            var path = PathString();
            var metadata = prop.ScrollMetadata
                ?? (value as IProvidesScrollMetadata)?.GetScrollMetadata()
                ?? value as ScrollMetadata // a cached prop passes its stored metadata
                ?? throw new InvalidOperationException($"The scroll prop at '{path}' has no metadata. Pass a ScrollMetadata or return a value that implements IProvidesScrollMetadata.");
            (_scrollProps ??= new(StringComparer.Ordinal))[path] = (metadata, Contains(_request.Reset, Path));
        }

        CollectOnce(prop);
    }

    private void CollectMergeable(InertiaProp prop)
    {
        if (Contains(_request.Reset, Path) || (_isPartial && !IsIncludedInPartialMetadata()))
        {
            return;
        }

        var path = PathString();
        var appendPaths = prop.AppendPaths;
        var prependPaths = prop.PrependPaths;

        // Scroll merge intent. Deliberate deviation 2: applied before any metadata is collected,
        // so a deferred scroll prop reports "{path}.{wrapper}" just like a resolved one.
        var wrapper = prop.ScrollWrapper;

        if (prop.IsDeepMerge)
        {
            (_deepMergeProps ??= []).Add(path);
        }
        else if (wrapper is null && appendPaths is not { Count: > 0 } && prependPaths is not { Count: > 0 })
        {
            (prop.AppendAtRoot ? _mergeProps ??= [] : _prependProps ??= []).Add(path);
        }
        else
        {
            AddPaths(ref _mergeProps, path, appendPaths, _request.MergeIntentPrepend ? null : wrapper);
            AddPaths(ref _prependProps, path, prependPaths, _request.MergeIntentPrepend ? wrapper : null);
        }

        AddPaths(ref _matchPropsOn, path, prop.MatchOnKeys);
    }

    // Adds "{path}.{suffix}" for each suffix. (A `suffixes ?? []` fallback would allocate an empty list per call.)
    private static void AddPaths(ref List<string>? target, string path, List<string>? suffixes, string? extraSuffix = null)
    {
        if (suffixes is not null)
        {
            foreach (var suffix in suffixes)
            {
                (target ??= []).Add($"{path}.{suffix}");
            }
        }

        if (extraSuffix is not null)
        {
            (target ??= []).Add($"{path}.{extraSuffix}");
        }
    }

    private void CollectOnce(InertiaProp prop)
    {
        if (!prop.IsOnce || (_isPartial && !IsIncludedInPartialMetadata()))
        {
            return;
        }

        var path = PathString();
        var expiresAt = prop.OnceExpiryMilliseconds;
        if (expiresAt is not null && !prop.OnceExpiryIsAbsolute)
        {
            expiresAt += _owner.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        }
        (_onceProps ??= new(StringComparer.Ordinal))[prop.OnceKey ?? path] = (path, expiresAt);
    }

    // collectLiveMetadata: Always props and children of resolved values bypass the partial filter, unlike once props.
    private void CollectLive(InertiaProp prop, bool parentWasResolved)
    {
        if (_isPartial && !(prop.IsAlways || parentWasResolved) && !IsIncludedInPartialMetadata())
        {
            return;
        }

        // A path is collected again when a loader returns a live prop: the returned prop's listeners replace the first ones in place.
        var live = _liveProps ??= [];
        var path = Path;
        for (var i = 0; i < live.Count; i++)
        {
            if (path.SequenceEqual(live[i].Path))
            {
                live[i] = (live[i].Path, prop.LiveSpec!);
                return;
            }
        }

        live.Add((PathString(), prop.LiveSpec!));
    }

    private bool PathMatchesPartialRequest(out bool excludesDescendant)
    {
        excludesDescendant = false;
        var path = Path;
        if (_request.Only is { } only && (_onlyIndexed && !path.Contains('.')
                ? !OnlyNamesTop(path)
                : _onlyPaths.Find(only, path) == Selection.None))
        {
            return false;
        }

        if (_request.Except is not { } except) return true;
        var excluded = _exceptPaths.Find(except, path);
        excludesDescendant = excluded == Selection.Descendant;
        return excluded != Selection.Match;
    }

    private bool IsIncludedInPartialMetadata()
    {
        if (_arrayPathLength > 0) return true;
        var path = Path;
        return (_request.Only is not { } only || _onlyPaths.Matches(only, path))
            && (_request.Except is not { } except || !_exceptPaths.Matches(except, path));
    }

    private bool IsArray(object? value, Type declaredType)
    {
        if (value is null or string) return false;
        if (value is JsonElement element) return element.ValueKind == JsonValueKind.Array;
        if (value is JsonNode node) return node is JsonArray;
        if (value is InertiaProp prop) return prop.ValueType != typeof(object) && _owner.TypeEntry(prop.ValueType).Info.Kind == JsonTypeInfoKind.Enumerable;
        if (value is InertiaPageWriter.PropertyValue member)
            return member.TypeInfo.Kind == JsonTypeInfoKind.Enumerable;
        return value is IEnumerable && _owner.TypeEntry(declaredType == typeof(object) ? value.GetType() : declaredType).Info.Kind == JsonTypeInfoKind.Enumerable;
    }

    private enum Selection { None, Match, Descendant }

    // Sort references, never the public header array. Ordering '.' before every other character groups a
    // parent's entire subtree immediately after it, even with siblings such as "a!", "a.b" and "a0".
    // The first half keeps every selector, for LeadsTo; the second drops redundant subtrees, so the two neighbours of a path
    // suffice for both directions of Find's test. Find, Matches and LeadsTo count towards the same probe threshold.
    private struct SelectorIndex
    {
        private string[]? _paths;
        private int _all, _count, _probes;

        public void Clear()
        {
            if (_paths is not null) ArrayPool<string>.Shared.Return(_paths, clearArray: true);
            this = default;
        }

        public bool Matches(string[] filters, ReadOnlySpan<char> path) =>
            Indexed(filters) ? Lookup(path) == Selection.Match : MatchesAny(filters, path);

        public bool LeadsTo(string[] filters, ReadOnlySpan<char> path) =>
            !Indexed(filters) ? LeadsToAny(filters, path) : Lookup(path) switch
            {
                Selection.Descendant => true,
                Selection.Match => HasDescendant(path), // An Always wrapper can bypass the parent exclusion.
                _ => false,
            };

        public Selection Find(string[] filters, ReadOnlySpan<char> path)
        {
            if (Indexed(filters)) return Lookup(path);
            return MatchesAny(filters, path) ? Selection.Match : LeadsToAny(filters, path) ? Selection.Descendant : Selection.None;
        }

        // A long header need not imply a wide page. Avoid renting and sorting for a handful of checks.
        private bool Indexed(string[] filters)
        {
            if (_paths is not null) return true;
            if (filters.Length < 16 || ++_probes <= 20) return false;

            _all = filters.Length;
            _paths = ArrayPool<string>.Shared.Rent(filters.Length * 2);
            var all = _paths.AsSpan(0, _all);
            filters.CopyTo(all);
            all.Sort(static (a, b) => Compare(a, b));
            var kept = _paths.AsSpan(_all, _all);
            foreach (var filter in all)
            {
                if (_count == 0 || !Covers(kept[_count - 1], filter)) kept[_count++] = filter;
            }

            return true;
        }

        private readonly Selection Lookup(ReadOnlySpan<char> path)
        {
            var paths = _paths.AsSpan(_all, _count);
            var low = LowerBound(paths, path);
            if (low < paths.Length && Compare(paths[low], path) == 0) return Selection.Match;
            if (low > 0 && Covers(paths[low - 1], path)) return Selection.Match;
            return low < paths.Length && Covers(path, paths[low]) ? Selection.Descendant : Selection.None;
        }

        // Whether a selector names a path below this one: the first selector ordered after it and its duplicates is in its subtree.
        private readonly bool HasDescendant(ReadOnlySpan<char> path)
        {
            var all = _paths.AsSpan(0, _all);
            var next = LowerBound(all, path);
            while (next < all.Length && all[next].Length == path.Length && Compare(all[next], path) == 0) next++;
            return next < all.Length && Covers(path, all[next]);
        }

        private static int LowerBound(ReadOnlySpan<string> paths, ReadOnlySpan<char> path)
        {
            var low = 0;
            var high = paths.Length;
            while (low < high)
            {
                var mid = (low + high) / 2;
                if (Compare(paths[mid], path) < 0) low = mid + 1;
                else high = mid;
            }

            return low;
        }

        private static bool Covers(ReadOnlySpan<char> parent, ReadOnlySpan<char> child) =>
            child.StartsWith(parent) && (child.Length == parent.Length || child[parent.Length] == '.');

        private static int Compare(ReadOnlySpan<char> left, ReadOnlySpan<char> right)
        {
            var i = left.CommonPrefixLength(right);
            if (i == left.Length || i == right.Length) return left.Length - right.Length;
            return left[i] == '.' ? -1 : right[i] == '.' ? 1 : left[i] - right[i];
        }
    }

    // path == filter, or path is a descendant of filter.
    internal static bool MatchesAny(string[] filters, ReadOnlySpan<char> path)
    {
        foreach (var filter in filters)
        {
            if (path.StartsWith(filter) && (path.Length == filter.Length || path[filter.Length] == '.'))
            {
                return true;
            }
        }

        return false;
    }

    // path is an ancestor of filter.
    internal static bool LeadsToAny(string[] filters, ReadOnlySpan<char> path)
    {
        foreach (var filter in filters)
        {
            if (filter.Length > path.Length && filter[path.Length] == '.' && filter.AsSpan().StartsWith(path))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Contains(string[]? list, ReadOnlySpan<char> value)
    {
        foreach (var item in list ?? [])
        {
            if (value.SequenceEqual(item))
            {
                return true;
            }
        }

        return false;
    }

    private int Push(string key)
    {
        var mark = _pathLength;
        EnsurePathCapacity(mark + key.Length + 1);
        if (mark > 0)
        {
            _path[_pathLength++] = '.';
        }
        else
        {
            _rootKey = key;
        }

        key.CopyTo(_path.AsSpan(_pathLength));
        _pathLength += key.Length;
        return mark;
    }

    private int Push(int index)
    {
        var mark = _pathLength;
        EnsurePathCapacity(mark + 12);
        if (mark > 0)
        {
            _path[_pathLength++] = '.';
        }
        else
        {
            _rootKey = null;
        }

        index.TryFormat(_path.AsSpan(_pathLength), out var written, default, CultureInfo.InvariantCulture);
        _pathLength += written;
        return mark;
    }

    private void EnsurePathCapacity(int capacity)
    {
        if (_path.Length >= capacity)
        {
            return;
        }

        var bigger = ArrayPool<char>.Shared.Rent(Math.Max(capacity, _path.Length * 2));
        Path.CopyTo(bigger);
        ArrayPool<char>.Shared.Return(_path);
        _path = bigger;
    }

    private void WriteList(JsonEncodedText name, List<string>? values)
    {
        if (values is not { Count: > 0 })
        {
            return;
        }

        _writer.WriteStartArray(name);
        WriteValues(values);
    }

    private void WriteValues(List<string> values)
    {
        foreach (var value in values)
        {
            _writer.WriteStringValue(value);
        }

        _writer.WriteEndArray();
    }

    private void WritePage(JsonEncodedText name, object? page)
    {
        switch (page)
        {
            case null:
                _writer.WriteNull(name);
                break;
            case int number:
                _writer.WriteNumber(name, number);
                break;
            case long number:
                _writer.WriteNumber(name, number);
                break;
            case string text:
                _writer.WriteString(name, text);
                break;
            default:
                throw new InvalidOperationException($"Scroll page values must be int, long, string or null, not '{page.GetType()}'.");
        }
    }
}

/// <summary>
/// Refreshes the due props of a response after completion, one after another as the walk resolves loaders.
/// </summary>
internal sealed class PropRefreshes(InertiaPageWriter owner)
{
    private readonly List<PropRefresh> _props = [];

    /// <summary>Creates the scope of a scoped loader (<c>Prop&lt;TService, T&gt;</c>), disposed when it finishes.</summary>
    public IServiceScopeFactory? Scopes { get; set; }

    public void Add(InertiaProp prop, ReadOnlySpan<char> path, in CachedProp hit)
    {
        var identity = HashCode.Combine(prop.Caching!.Key, hit.FreshUntil, hit.Stamp);
        if (prop.Refresh is not null && owner.Refreshes.CoolingDown(identity)) return;
        _props.Add(new PropRefresh(prop, new string(path), hit, identity));
    }

    /// <summary>Keeps the props whose refresh this response claims (a key read twice, or refreshing elsewhere, is dropped); false for none.</summary>
    public bool Claim()
    {
        for (var i = _props.Count - 1; i >= 0; i--)
        {
            var item = _props[i];
            if (owner.Caching.TryBeginRefresh(item.Key, out var claim, item.Tags))
            {
                if (owner.Refreshes.TryReserveProp())
                {
                    item.Claim = claim;
                    item.Claimed();
                    continue;
                }
                owner.Caching.EndRefresh(item.Key, claim);
            }
            _props.RemoveAt(i);
        }

        return _props.Count > 0;
    }

    public void Schedule() => owner.Refreshes.Enqueue(new RefreshWork(RunAsync, Release, "prop"));

    private void Release()
    {
        foreach (var item in _props)
        {
            owner.Caching.EndRefresh(item.Key, item.Claim);
            item.ReleaseIfPending(owner.Refreshes);
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var item in _props)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await item.RunAsync(owner, Scopes!, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                owner.Caching.LogRefreshFailure(ex, $"the prop '{item.Path}'");
            }
        }
    }
}
