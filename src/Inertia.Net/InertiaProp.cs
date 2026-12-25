using System.Text.Json;
using System.Text.Json.Serialization;

namespace Inertia.Net;

/// <summary>
/// A page prop with Inertia loading behavior (lazy, optional, deferred, always, merge, once, scroll, rescue, parallel, cached, live).
/// Create instances with the factories on <see cref="Inertia"/>; the fluent methods mutate and return the same instance.
/// Do not share prop instances across requests.
/// </summary>
[JsonConverter(typeof(InertiaPropJsonConverter))]
public abstract partial class InertiaProp
{
    private protected InertiaProp()
    {
    }

    internal PropLoad Load;
    internal string Group = "default";
    internal bool IsAlways;
    internal bool IsOnce;
    internal bool IsMerge;
    internal bool IsDeepMerge;
    internal bool ShouldRescue;
    internal bool IsParallel;
    internal PropCaching? Caching; // one reference, set only by Cache(): 8 bytes per prop rather than 16
    internal LiveSpec? LiveSpec; // one reference, set only by Live(), like Caching
    private Extras? _extras; // settings few props use, allocated by the first of them that is set

    private Extras More => _extras ??= new();
    internal PropRefreshSettings? Refresh => _extras?.Refresh;

    internal string? OnceKey { get => _extras?.OnceKey; set => More.OnceKey = value; }
    internal long? OnceExpiryMilliseconds { get => _extras?.OnceExpiryMilliseconds; set => More.OnceExpiryMilliseconds = value; }
    internal bool OnceExpiryIsAbsolute { get => _extras?.OnceExpiryIsAbsolute ?? false; set => More.OnceExpiryIsAbsolute = value; }
    internal bool OnceFresh { get => _extras?.OnceFresh ?? false; set => More.OnceFresh = value; }
    internal bool AppendAtRoot { get => _extras?.AppendAtRoot ?? true; set => More.AppendAtRoot = value; }
    private bool _explicitRootMerge { get => _extras?.ExplicitRootMerge ?? false; set => More.ExplicitRootMerge = value; }
    internal List<string>? AppendPaths { get => _extras?.AppendPaths; set => More.AppendPaths = value; }
    internal List<string>? PrependPaths { get => _extras?.PrependPaths; set => More.PrependPaths = value; }
    internal List<string>? MatchOnKeys { get => _extras?.MatchOnKeys; set => More.MatchOnKeys = value; }
    internal string? ScrollWrapper { get => _extras?.ScrollWrapper; set => More.ScrollWrapper = value; }
    internal ScrollMetadata? ScrollMetadata { get => _extras?.ScrollMetadata; set => More.ScrollMetadata = value; }
    internal bool IsSentWhenCached => _extras?.SentWhenCached ?? false;
    internal bool SkipsUnchanged => _extras?.SkipsUnchanged ?? false;
    internal bool SendsChangedRows => _extras?.SendsChangedRows ?? false;
    internal TableReads? Tables { get => _extras?.Tables; set => More.Tables = value; }
    internal long TimeoutTicks { get => _extras?.TimeoutTicks ?? 0; set => More.TimeoutTicks = value; } // 0 for none

    private sealed class Extras
    {
        public PropRefreshSettings? Refresh;
        public string? OnceKey;
        public long? OnceExpiryMilliseconds;
        public bool OnceExpiryIsAbsolute;
        public bool OnceFresh;
        public bool AppendAtRoot = true;
        public bool ExplicitRootMerge;
        public List<string>? AppendPaths;
        public List<string>? PrependPaths;
        public List<string>? MatchOnKeys;
        public string? ScrollWrapper;
        public ScrollMetadata? ScrollMetadata;
        public long TimeoutTicks;
        public bool SentWhenCached;
        public bool SkipsUnchanged;
        public bool SendsChangedRows;
        public TableReads? Tables;
    }

    // Set once any prop is marked Parallel(): until then no render pays for the planning walk.
    internal static volatile bool ParallelUsed;

    /// <summary>The declared type of the value, used to pick the <see cref="System.Text.Json.Serialization.Metadata.JsonTypeInfo"/>.</summary>
    internal abstract Type ValueType { get; }

    /// <summary>The value of a prop made from a value rather than a loader.</summary>
    internal virtual bool TryGetValue(out object? value)
    {
        value = null;
        return false;
    }

    /// <summary>Whether the prop has a <see cref="Task{TResult}"/> or <see cref="ValueTask{TResult}"/> loader.</summary>
    internal abstract bool HasAsyncLoader { get; }
    internal virtual bool HasLoader => HasAsyncLoader;

    /// <summary>Whether the loader resolves a service (<c>Prop&lt;TService, T&gt;</c>), so a resolve outside the request needs a scope.</summary>
    internal virtual bool UsesServices => false;

    /// <summary>Returns the constant value or runs the loader; <paramref name="services"/> is the scope a scoped loader resolves from.</summary>
    internal ValueTask<object?> ResolveAsync(IServiceProvider? services, CancellationToken cancellationToken) =>
        Tables is { } tables ? ResolveTrackedAsync(tables, services, cancellationToken) : ResolveTimedAsync(services, cancellationToken);

    private ValueTask<object?> ResolveTimedAsync(IServiceProvider? services, CancellationToken cancellationToken) =>
        TimeoutTicks == 0 ? ResolveCoreAsync(services, cancellationToken) : ResolveWithTimeoutAsync(services, cancellationToken);

    private async ValueTask<object?> ResolveTrackedAsync(TableReads tables, IServiceProvider? services, CancellationToken cancellationToken)
    {
        TableReads.Current.Value = tables; // for this loader only: an async method restores the caller's value when it returns
        return await ResolveTimedAsync(services, cancellationToken);
    }

    private protected abstract ValueTask<object?> ResolveCoreAsync(IServiceProvider? services, CancellationToken cancellationToken);

    private async ValueTask<object?> ResolveWithTimeoutAsync(IServiceProvider? services, CancellationToken cancellationToken)
    {
        var timeout = TimeSpan.FromTicks(TimeoutTicks);
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            // WaitAsync: a loader that ignores its token is abandoned at the timeout rather than holding the request.
            return await ResolveCoreAsync(services, timeoutSource.Token).AsTask().WaitAsync(timeoutSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutSource.IsCancellationRequested)
        {
            throw new TimeoutException($"The prop loader did not finish within {timeout}.", ex);
        }
    }

    /// <summary>Resolves the prop once: the client keeps it and skips it on later visits.</summary>
    /// <param name="key">Custom once key (defaults to the prop path).</param>
    /// <param name="until">How long the client may keep the value.</param>
    public InertiaProp Once(string? key = null, TimeSpan? until = null)
    {
        IsOnce = true;
        if (key is not null)
        {
            OnceKey = key;
        }

        if (until is { } ttl)
        {
            OnceExpiryMilliseconds = (long)ttl.TotalMilliseconds;
            OnceExpiryIsAbsolute = false;
        }

        return this;
    }

    /// <summary>Sets the once key (implies <see cref="Once"/>).</summary>
    public InertiaProp As(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Once(key);
    }

    /// <summary>Sets how long the client may keep a once prop (implies <see cref="Once"/>).</summary>
    public InertiaProp Until(TimeSpan ttl) => Once(until: ttl);

    /// <summary>
    /// Sets the fixed instant after which the client requests a fresh once prop on its next visit (implies <see cref="Once"/>).
    /// Replaces a previously configured duration.
    /// </summary>
    /// <param name="deadline">The expiry instant, regardless of when the prop loads.</param>
    public InertiaProp ExpiresAt(DateTimeOffset deadline)
    {
        IsOnce = true;
        var milliseconds = deadline.ToUnixTimeMilliseconds();
        // The client treats zero as no expiry. Use the preceding millisecond for that one timestamp.
        OnceExpiryMilliseconds = milliseconds == 0 ? -1 : milliseconds;
        OnceExpiryIsAbsolute = true;
        return this;
    }

    /// <summary>Forces a once prop to be sent even when the client already has it (implies <see cref="Once"/>).</summary>
    public InertiaProp Fresh(bool fresh = true)
    {
        IsOnce = true;
        OnceFresh = fresh;
        return this;
    }

    /// <summary>Merges by appending, at the root (<paramref name="path"/> null) or at a nested path.</summary>
    /// <param name="path">Nested path to append at, relative to the prop.</param>
    /// <param name="matchOn">Key used to match items, relative to <paramref name="path"/>.</param>
    /// <exception cref="InvalidOperationException">The prop is live, or a root <see cref="Prepend"/> was already requested.</exception>
    public InertiaProp Append(string? path = null, string? matchOn = null) => AddMergePath(append: true, path, matchOn);

    /// <summary>Merges by prepending, at the root (<paramref name="path"/> null) or at a nested path.</summary>
    /// <param name="path">Nested path to prepend at, relative to the prop.</param>
    /// <param name="matchOn">Key used to match items, relative to <paramref name="path"/>.</param>
    /// <exception cref="InvalidOperationException">The prop is live, or a root <see cref="Append"/> was already requested.</exception>
    public InertiaProp Prepend(string? path = null, string? matchOn = null) => AddMergePath(append: false, path, matchOn);

    /// <summary>Deep merges the value into the client's existing value.</summary>
    public InertiaProp DeepMerge()
    {
        ThrowIfNotMergeable();
        IsMerge = true;
        IsDeepMerge = true;
        return this;
    }

    /// <summary>Adds keys used to match merged items (implies merge); repeated calls accumulate.</summary>
    public InertiaProp MatchOn(params string[] keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ThrowIfNotMergeable();
        IsMerge = true;
        (MatchOnKeys ??= []).AddRange(keys);
        return this;
    }

    /// <summary>When the loader throws, logs the exception and reports the prop in <c>rescuedProps</c> instead of failing the page.</summary>
    public InertiaProp Rescue(bool rescue = true)
    {
        ShouldRescue = rescue;
        return this;
    }

    /// <summary>
    /// Cancels the loader's token after <paramref name="timeout"/> and stops waiting for it. With <see cref="Rescue"/> the prop is then
    /// listed in <c>rescuedProps</c>; without it the render fails with a <see cref="TimeoutException"/>, as for any loader exception.
    /// A synchronous loader cannot be interrupted: it finishes before the timeout is checked.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is not positive.</exception>
    public InertiaProp Timeout(TimeSpan timeout)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        TimeoutTicks = timeout.Ticks;
        return this;
    }

    /// <summary>
    /// Starts the loader before the props walk reaches it, concurrently with the other parallel props of the render (at most
    /// <see cref="InertiaPropsOptions.MaxConcurrency"/> at a time). Props are resolved one after another unless marked, because loaders
    /// commonly share request-scoped services that are not thread-safe: a parallel loader must not use the request's <c>DbContext</c>
    /// (use <c>IDbContextFactory</c> or a scope of its own) or touch the <c>HttpContext</c>. A <c>Prop&lt;TService, T&gt;</c> loader gets
    /// a scope of its own here, so its service is not the request's instance.
    /// Top-level props and props in literal objects (<see cref="InertiaProps"/> and other string-keyed dictionaries) start early; elsewhere
    /// the prop resolves in turn. Loaders of props that are not part of the response are never started.
    /// </summary>
    /// <exception cref="InvalidOperationException">The prop is a value or has a synchronous loader.</exception>
    public InertiaProp Parallel()
    {
        if (!HasAsyncLoader)
        {
            throw new InvalidOperationException("Parallel() needs an async (Task or ValueTask) loader; values and synchronous loaders are resolved in turn.");
        }

        IsParallel = true;
        ParallelUsed = true;
        return this;
    }

    /// <summary>
    /// Keeps the resolved value as JSON in the cache (<see cref="IInertiaCacheStore"/>; by default the app's <c>IMemoryCache</c>) under
    /// <paramref name="key"/> for <paramref name="duration"/>: while it is cached the loader does not run and the JSON is written as it is.
    /// Every request that uses the key gets the same value, so put the user or tenant in the key for data that depends on them
    /// (<c>$"orders:{userId}"</c>). Only the loading changes: an optional, deferred, merged or once prop keeps that behavior. The value
    /// must be plain data, without <see cref="InertiaProp"/> values inside it. Concurrent misses share one cache fill per key and app
    /// instance; if it fails or is cancelled, a waiting request retries with its own loader. Remove or replace values with <see cref="IInertiaCache"/>.
    /// </summary>
    /// <param name="key">The cache key, unique to the value; keys live in their own space, apart from the app's cache keys.</param>
    /// <param name="duration">How long the value is reused, from when it was resolved.</param>
    public InertiaProp Cache(string key, TimeSpan duration) => Cache(key, duration, staleFor: null);

    /// <summary>
    /// Caches the value like <see cref="Cache(string, TimeSpan)"/>, and once <paramref name="duration"/> has passed keeps serving it for
    /// <paramref name="staleFor"/> more (stale-while-revalidate): a request that reads a stale value gets it at once, and the loader runs
    /// on a bounded background worker after that response has been sent, to store a fresh value. The loader must use singleton services
    /// or create its own scope (a <c>Prop&lt;TService, T&gt;</c> loader gets one); the HttpContext cannot be used. One refresh runs per key
    /// and app instance at a time; a refresh that fails keeps the stale value. Past both times the loader runs during the request again.
    /// </summary>
    /// <param name="key">The cache key, unique to the value; keys live in their own space, apart from the app's cache keys.</param>
    /// <param name="duration">How long the value is fresh, from when it was resolved.</param>
    /// <param name="staleFor">How long a value past <paramref name="duration"/> is still served while it is refreshed; null or zero for none.</param>
    /// <param name="tags">Tags that remove the value with <see cref="IInertiaCache.RemoveByTagAsync"/>, e.g. <c>[$"user:{userId}"]</c>.</param>
    public InertiaProp Cache(string key, TimeSpan duration, TimeSpan? staleFor = null, IEnumerable<string>? tags = null)
    {
        return SetCaching(PropCaching.Create(key, duration, staleFor, tags));
    }

    /// <summary>
    /// After Cache(), refresh on an included hit during the last <paramref name="beforeExpiry"/> of freshness.
    /// The window is shortened by up to 20% per key and deadline to spread work. It must be positive and shorter
    /// than the fresh duration. The loader runs after the response, without request state; scoped loaders get a new scope.
    /// </summary>
    public InertiaProp RefreshAhead(TimeSpan beforeExpiry)
    {
        var refresh = RefreshSettings();
        ArgumentOutOfRangeException.ThrowIfLessThan(beforeExpiry, TimeSpan.FromMilliseconds(1));
        PropRefreshSettings.Validate(Caching!, beforeExpiry, refresh.Validation?.Tags);
        refresh.BeforeExpiry = beforeExpiry;
        return this;
    }

    /// <summary>
    /// On background refresh, compare a top-level JSON string or number at <paramref name="revisionProperty"/> with
    /// the authoritative revision returned by <paramref name="readRevision"/> in a fresh scope. Equal revisions renew
    /// the cached JSON without loading. A change reloads and verifies the new revision, then evicts dependent cache tags
    /// (distinct from this prop's own tags). Missing or invalid revisions leave freshness unchanged.
    /// Use after Cache() with a stale window or RefreshAhead(). Do not capture request services.
    /// </summary>
    public InertiaProp RefreshIfChanged(string revisionProperty, Func<IServiceProvider, CancellationToken, ValueTask<string?>> readRevision,
        IEnumerable<string>? invalidateTags = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(revisionProperty);
        ArgumentNullException.ThrowIfNull(readRevision);
        var refresh = RefreshSettings();
        var tags = invalidateTags?.Distinct(StringComparer.Ordinal).ToArray() ?? [];
        foreach (var tag in tags) ArgumentException.ThrowIfNullOrWhiteSpace(tag, nameof(invalidateTags));
        PropRefreshSettings.Validate(Caching!, refresh.BeforeExpiry, tags);
        refresh.Validation = new(revisionProperty, readRevision, tags);
        return this;
    }

    private PropRefreshSettings RefreshSettings()
    {
        if (Caching is null) throw new InvalidOperationException("Call Cache() before configuring refresh.");
        return More.Refresh ??= new();
    }

    /// <summary>
    /// Sends a deferred prop with the page when its value is already cached, instead of leaving it for a second request; a stale value counts and
    /// is refreshed as usual. Without a cached value the prop is deferred. Call after <see cref="Defer"/> and <c>Cache()</c>:
    /// <c>Defer(LoadStats).Cache("stats", TimeSpan.FromMinutes(5)).SendWhenCached()</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The prop is not deferred, or not cached.</exception>
    public InertiaProp SendWhenCached()
    {
        if (Load != PropLoad.Deferred || Caching is null)
        {
            throw new InvalidOperationException("SendWhenCached() applies to cached deferred props: call Defer() and Cache() first.");
        }

        More.SentWhenCached = true;
        return this;
    }

    /// <summary>
    /// Leaves the prop out of a partial reload when the browser already holds the same value, so a poll or live reload that finds nothing new
    /// sends almost nothing. The loader still runs. Needs the <c>inertia-props.ts</c> client helper, which tells the server what it holds and
    /// puts the value back; without it the prop is sent as usual. Applies to top-level props with plain data, not to nested props, values that hold
    /// other props, output-cached pages or pages with <see cref="InertiaOptions.PreserveBigIntegers"/>: those are sent whole.
    /// </summary>
    /// <exception cref="InvalidOperationException">The prop is a merge, deep-merge or scroll prop.</exception>
    public InertiaProp SkipUnchanged()
    {
        if (IsMerge) throw new InvalidOperationException(HeldMergeMessage);
        More.SkipsUnchanged = true;
        return this;
    }

    /// <summary>
    /// Like <see cref="SkipUnchanged"/>, and when part of a list changed, sends only the rows the browser does not have together with where each row
    /// goes: added, changed, removed and moved rows all work. The rows sent lately are kept in memory
    /// (<see cref="InertiaPropsOptions.ChangedRowsMaxBytes"/>); without them, or when most of the list changed, the list is sent whole.
    /// </summary>
    /// <exception cref="InvalidOperationException">The prop is a merge, deep-merge or scroll prop.</exception>
    public InertiaProp SendChangedRows()
    {
        SkipUnchanged();
        More.SendsChangedRows = true;
        return this;
    }

    private const string HeldMergeMessage = "SkipUnchanged() and SendChangedRows() are not supported on merge props (including deep-merge and scroll props): the client merges those into what it has.";

    /// <summary>Excludes the prop from the initial load; the client fetches it afterwards with its group.</summary>
    public InertiaProp Defer(string group = "default")
    {
        ArgumentNullException.ThrowIfNull(group);
        Load = PropLoad.Deferred;
        Group = group;
        return this;
    }

    /// <summary>Sets the deferred group (implies <see cref="Defer"/>).</summary>
    public InertiaProp WithGroup(string group) => Defer(group);

    /// <summary>
    /// Makes the prop live: when <paramref name="event"/> is broadcast, clients showing the page reload the prop, or apply the value the
    /// broadcast carries. Repeatable: every call adds a listener. The prop keeps its other behavior (deferred, optional, once, always,
    /// shared); merge and scroll props cannot be live.
    /// </summary>
    /// <exception cref="InvalidOperationException">The prop is a merge, deep-merge or scroll prop.</exception>
    public InertiaProp Live(LiveEvent @event)
    {
        ArgumentNullException.ThrowIfNull(@event);
        ThrowIfMerge(); // the event's name and channel were validated when it was created
        (LiveSpec ??= new LiveSpec()).Listeners.Add((@event.Channel, @event.Name));
        return this;
    }

    /// <summary>Makes the prop live on <paramref name="channel"/> for each of <paramref name="events"/>. See <see cref="Live(LiveEvent)"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="events"/> is empty or holds an empty name, or the channel has no name.</exception>
    /// <exception cref="InvalidOperationException">The prop is a merge, deep-merge or scroll prop.</exception>
    public InertiaProp Live(LiveChannel channel, params string[] events)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (channel.Name is null)
        {
            throw new ArgumentException("The channel must be created with a name.", nameof(channel));
        }

        if (events.Length == 0)
        {
            throw new ArgumentException("A live prop needs at least one event.", nameof(events));
        }

        foreach (var name in events)
        {
            if (string.IsNullOrEmpty(name))
            {
                throw new ArgumentException("Live event names cannot be null or empty.", nameof(events));
            }
        }

        ThrowIfMerge();
        var spec = LiveSpec ??= new LiveSpec();
        foreach (var name in events)
        {
            spec.Listeners.Add((channel, name));
        }

        return this;
    }

    /// <summary>
    /// Sets the shortest time between two reloads of this live prop triggered by broadcasts (the client's default is one second). Values
    /// carried in a broadcast are applied at once.
    /// </summary>
    /// <param name="window">A positive window, sent in whole milliseconds.</param>
    /// <exception cref="InvalidOperationException">The prop is not live.</exception>
    public InertiaProp Throttle(TimeSpan window)
    {
        if (LiveSpec is null)
        {
            throw new InvalidOperationException("Throttle() applies to live props: call Live(...) first.");
        }

        var ms = (long)window.TotalMilliseconds;
        ArgumentOutOfRangeException.ThrowIfLessThan(ms, 1, nameof(window));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ms, int.MaxValue, nameof(window));
        LiveSpec.ThrottleMs = (int)ms;
        return this;
    }

    private void ThrowIfMerge()
    {
        if (IsMerge)
        {
            throw new InvalidOperationException(LiveMergeMessage);
        }
    }

    private const string LiveMergeMessage = "Live updates are not supported on merge props (including deep-merge and scroll props): a live prop is reloaded whole.";

    private void ThrowIfNotMergeable()
    {
        if (LiveSpec is not null)
        {
            throw new InvalidOperationException(LiveMergeMessage);
        }

        if (SkipsUnchanged) throw new InvalidOperationException(HeldMergeMessage);
    }

    private InertiaProp AddMergePath(bool append, string? path, string? matchOn)
    {
        ThrowIfNotMergeable();
        if (path is null && _explicitRootMerge && AppendAtRoot != append)
        {
            throw new InvalidOperationException("Append() and Prepend() cannot both be used at the root of a prop.");
        }

        IsMerge = true;
        if (path is null)
        {
            _explicitRootMerge = true;
            AppendAtRoot = append;
            if (matchOn is not null)
            {
                (MatchOnKeys ??= []).Add(matchOn);
            }

            return this;
        }

        (append ? AppendPaths ??= [] : PrependPaths ??= []).Add(path);
        if (matchOn is not null)
        {
            (MatchOnKeys ??= []).Add($"{path}.{matchOn}");
        }

        return this;
    }
}

internal enum PropLoad
{
    Eager,
    Optional,
    Deferred,
}

// System.Text.Json reads [JsonConverter] without inheritance, so the runtime type needs it too (a prop in a slot Inertia.Net does not walk).
[JsonConverter(typeof(InertiaPropJsonConverter))]
internal sealed class InertiaProp<T> : InertiaProp
{
    private readonly T? _value;
    private readonly Delegate? _loader; // Keep either loader as-is, without allocating an adapter closure.

    private InertiaProp(T? value, Delegate? loader)
    {
        _value = value;
        _loader = loader;
    }

    internal static InertiaProp<T> FromValue(T value) => new(value, null);

    internal static InertiaProp<T> FromLoader(Func<CancellationToken, ValueTask<T>> loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        return new(default, loader);
    }

    internal static InertiaProp<T> FromAnyLoader(Delegate loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        return new(default, loader);
    }

    internal static InertiaProp<T> FromLoader(Func<T> loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        return new(default, loader);
    }

    internal static InertiaProp<T> FromScopedLoader<TService>(Func<TService, CancellationToken, ValueTask<T>> loader)
        where TService : notnull
    {
        ArgumentNullException.ThrowIfNull(loader);
        return new(default, new Func<IServiceProvider?, CancellationToken, ValueTask<T>>((services, cancellationToken) =>
            loader(services?.GetService(typeof(TService)) is TService service ? service : throw new MissingPropServiceException(typeof(TService)), cancellationToken)));
    }

    internal override Type ValueType => typeof(T);

    internal override bool TryGetValue(out object? value)
    {
        value = _value;
        return _loader is null;
    }

    // Exact type: delegate variance makes a Func<Task<object>> a Func<object> too.
    internal override bool HasAsyncLoader => _loader is not null && _loader.GetType() != typeof(Func<T>);
    internal override bool HasLoader => _loader is not null;

    internal override bool UsesServices => _loader is Func<IServiceProvider?, CancellationToken, ValueTask<T>>;

    // Values, synchronous loaders and loaders that complete at once skip the async state machine.
    private protected override ValueTask<object?> ResolveCoreAsync(IServiceProvider? services, CancellationToken cancellationToken) => _loader switch
    {
        null => new(_value),
        Func<T> syncLoader when syncLoader.GetType() == typeof(Func<T>) => new(syncLoader()),
        Func<CancellationToken, ValueTask<T>> loader => Box(loader(cancellationToken)),
        Func<Task<T>> loader => Box(new ValueTask<T>(loader())),
        Func<CancellationToken, Task<T>> loader => Box(new ValueTask<T>(loader(cancellationToken))),
        Func<ValueTask<T>> loader => Box(loader()),
        _ => Box(((Func<IServiceProvider?, CancellationToken, ValueTask<T>>)_loader)(services, cancellationToken)),
    };

    private static ValueTask<object?> Box(ValueTask<T> pending) => pending.IsCompletedSuccessfully ? new(pending.Result) : AwaitAsync(pending);

    [System.Runtime.CompilerServices.AsyncMethodBuilder(typeof(System.Runtime.CompilerServices.PoolingAsyncValueTaskMethodBuilder<>))]
    private static async ValueTask<object?> AwaitAsync(ValueTask<T> pending) => await pending;
}

/// <summary>A scoped loader's service is not registered; the props writer rethrows it naming the prop path.</summary>
internal sealed class MissingPropServiceException(Type serviceType) : InvalidOperationException($"No service of type '{serviceType}' is registered.")
{
    public Type ServiceType { get; } = serviceType;
}

/// <summary>
/// Lets System.Text.Json (including source-generated contexts) accept types with <see cref="InertiaProp"/> members.
/// Props are only ever written by Inertia.Net; serializing one directly throws.
/// </summary>
public sealed class InertiaPropJsonConverter : JsonConverter<InertiaProp>
{
    /// <inheritdoc />
    public override bool CanConvert(Type typeToConvert) => typeof(InertiaProp).IsAssignableFrom(typeToConvert);

    /// <inheritdoc />
    public override InertiaProp Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new InvalidOperationException("InertiaProp values can only be serialized by Inertia.Net");

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, InertiaProp value, JsonSerializerOptions options) =>
        throw new InvalidOperationException("InertiaProp values can only be serialized by Inertia.Net");
}
