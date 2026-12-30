using System.Buffers;
using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.Unicode;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.ObjectPool;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Inertia.Net;

/// <summary>Writes the page object (protocol §1) into a pooled buffer. Singleton; holds no per-request state.</summary>
internal sealed partial class InertiaPageWriter : IDisposable
{
    private static readonly JavaScriptEncoder HtmlSafeEncoder = CreateHtmlSafeEncoder();

    // Fixed page keys, encoded once: ASCII letters, which every encoder writes the same.
    private static readonly JsonEncodedText ComponentName = JsonEncodedText.Encode("component"), PropsName = JsonEncodedText.Encode("props"),
        UrlName = JsonEncodedText.Encode("url"), VersionName = JsonEncodedText.Encode("version"),
        PreserveBigIntegersName = JsonEncodedText.Encode("preserveBigIntegers"), ClearHistoryName = JsonEncodedText.Encode("clearHistory"),
        EncryptHistoryName = JsonEncodedText.Encode("encryptHistory"), FlashName = JsonEncodedText.Encode("flash"),
        PreserveFragmentName = JsonEncodedText.Encode("preserveFragment");

    // The errors prop when there are none (the common case). Never mutated: the props walk only reads it.
    internal static readonly InertiaProp NoErrors = Inertia.Always(new InertiaProps());

    private static readonly ObjectPool<List<PropEntry>> EntryLists = new DefaultObjectPool<List<PropEntry>>(new EntryListPolicy());

    private sealed class EntryListPolicy : PooledObjectPolicy<List<PropEntry>>
    {
        public override List<PropEntry> Create() => [];

        public override bool Return(List<PropEntry> entries)
        {
            entries.Clear();
            // Do not retain unusually large pages in the pool.
            return entries.Capacity <= 1024;
        }
    }

    private readonly ConcurrentDictionary<Type, bool> _containsProps = new();
    private readonly ConcurrentDictionary<Type, (JsonTypeInfo Info, bool ContainsProps)> _types = new();
    private readonly ConcurrentDictionary<Type, JsonPropertyInfo[]> _propSlots = new();
    private readonly (JsonSerializerContext Context, bool Matches)[] _generated;
    private readonly ConcurrentDictionary<(JsonPropertyInfo Property, JsonNumberHandling? Handling), JsonTypeInfo> _propertySerializers = new();
    private readonly ConcurrentDictionary<(JsonConverter? Converter, JsonNumberHandling? Handling), JsonSerializerOptions> _memberOptions = new();
    private readonly ConcurrentDictionary<Type, object> _defaultValues = new();
    private const int LinearScanLimit = 16;
    private const int MinPageCapacity = 4096, MaxPageCapacityHint = 8 * 1024 * 1024, MaxComponentHints = 1024;
    private readonly ConcurrentDictionary<string, ComponentHints> _hints = new(StringComparer.Ordinal);

    /// <summary>The encoded sharedProps list of a page whose shared keys are errors and the option shares, for one encoder.</summary>
    internal sealed record SharedKeyList(int Version, JsonEncodedText[] Keys);

    // One per writer encoder: the HTML page writer's and the JSON writer's.
    internal SharedKeyList? HtmlSharedKeys, JsonSharedKeys;
    private int _hintCount;
    private readonly ObjectPool<PropsWriter> _propsWriters;
    private readonly JsonWriterOptions _jsonWriterOptions;
    private readonly JsonWriterOptions _htmlWriterOptions;
    private readonly JsonWriterOptions _htmlPageWriterOptions;

    private readonly VersionProvider _versionProvider;
    private readonly Lazy<InertiaPageWriter> _alternateIntegers;

    internal bool PreserveBigIntegers { get; }

    internal InertiaPageWriter ForBigIntegers(bool? preserve) =>
        preserve is null || preserve == PreserveBigIntegers ? this : _alternateIntegers.Value;

    public InertiaPageWriter(
        IOptions<InertiaOptions> options,
        IOptions<HttpJsonOptions> jsonOptions,
        TimeProvider timeProvider,
        ILogger<InertiaPageWriter> logger,
        VersionProvider versionProvider,
        InertiaMetrics metrics,
        InertiaRefreshQueue refreshes,
        InertiaCaching caching,
        PageComponentCheck pages,
        bool? preserveBigIntegers = null)
    {
        Options = options.Value;
        PreserveBigIntegers = preserveBigIntegers ?? Options.PreserveBigIntegers;
        _alternateIntegers = new Lazy<InertiaPageWriter>(() => new InertiaPageWriter(options, jsonOptions, timeProvider, logger,
            versionProvider, metrics, refreshes, caching, pages, !PreserveBigIntegers));
        TimeProvider = timeProvider;
        Logger = logger;
        Metrics = metrics;
        Refreshes = refreshes;
        Caching = caching;
        Pages = pages.Enabled ? pages : null;
        _versionProvider = versionProvider;

        var source = jsonOptions.Value.SerializerOptions;
        var serializerOptions = new JsonSerializerOptions(source)
        {
            TypeInfoResolver = source.TypeInfoResolver is null
                ? InertiaJsonContext.Default
                : JsonTypeInfoResolver.Combine(source.TypeInfoResolver, InertiaJsonContext.Default),
        };
        if (PreserveBigIntegers)
        {
            BigIntegerConverters.AddTo(serializerOptions.Converters);
        }

        // Declared property names (and enum names) are pre-encoded with the options encoder, not the writer's. The default encoder
        // escapes '<', '>' and '&'; a custom one such as UnsafeRelaxedJsonEscaping does not, so a name could close the page
        // <script>. The HTML-safe encoder replaces it; like the relaxed one, it leaves non-ASCII text unescaped.
        if (source.Encoder is { } encoder && !ReferenceEquals(encoder, JavaScriptEncoder.Default))
        {
            serializerOptions.Encoder = HtmlSafeEncoder;
        }

        serializerOptions.MakeReadOnly();
        SerializerOptions = serializerOptions;
        _generated = GeneratedContexts(source);
        var maxDepth = serializerOptions.MaxDepth == 0 ? 64 : serializerOptions.MaxDepth;
        _jsonWriterOptions = new JsonWriterOptions { Encoder = source.Encoder, Indented = serializerOptions.WriteIndented, MaxDepth = maxDepth };
        _htmlWriterOptions = new JsonWriterOptions { Encoder = HtmlSafeEncoder, MaxDepth = maxDepth };
        // Opt-in: the pass that escapes every '<' after the page is written keeps the script element closed on its own.
        _htmlPageWriterOptions = options.Value.CompactHtmlPageJson
            ? new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = maxDepth }
            : _htmlWriterOptions;
        _propsWriters = new DefaultObjectPool<PropsWriter>(new PropsWriterPolicy(this));
    }

    public InertiaOptions Options { get; }

    public JsonSerializerOptions SerializerOptions { get; }

    public TimeProvider TimeProvider { get; }

    public ILogger Logger { get; }

    public InertiaMetrics Metrics { get; }

    public InertiaRefreshQueue Refreshes { get; }

    /// <summary>The store access for <see cref="InertiaProp.Cache(string, TimeSpan)"/> values.</summary>
    public InertiaCaching Caching { get; }

    /// <summary>The Development pages check, or null while it is off (no per-render lookup).</summary>
    public PageComponentCheck? Pages { get; }

    /// <summary>
    /// Writer options for the page <c>&lt;script&gt;</c> of an HTML response. Only <c>&lt;</c> needs escaping there, and
    /// <see cref="PooledBufferWriter.EscapeHtmlScriptData"/> escapes every one after the page is written, so values keep the short JSON
    /// escapes (<c>\"</c>, and <c>/</c>, <c>&amp;</c>, <c>'</c> as they are) instead of six-byte <c>\uXXXX</c> ones.
    /// </summary>
    public JsonWriterOptions HtmlPageWriterOptions => _htmlPageWriterOptions;

    /// <summary>Writer options for JSON responses (the app's encoder and indentation).</summary>
    public JsonWriterOptions JsonWriterOptions => _jsonWriterOptions;

    internal async ValueTask<JsonElement> WriteBroadcastAsync(HttpContext context, object props)
    {
        context.RequestAborted.ThrowIfCancellationRequested();
        using var buffer = new PooledBufferWriter(256);
        var entries = EntryLists.Get();
        var resolver = _propsWriters.Get();
        try
        {
            if (props is IEnumerable<KeyValuePair<string, object?>> dictionary)
            {
                foreach (var (key, value) in dictionary) entries.Add(new(key, value, typeof(object)));
            }
            else
            {
                var info = SerializerOptions.GetTypeInfo(props.GetType());
                if (info.Kind == JsonTypeInfoKind.Dictionary && props is IDictionary typed)
                {
                    var keys = DictionaryKeys(typed, info);
                    var index = 0;
                    foreach (DictionaryEntry item in typed)
                        entries.Add(new(keys[index++], item.Value, info.ElementType ?? typeof(object)));
                }
                else if (info.Kind == JsonTypeInfoKind.Object)
                {
                    info.OnSerializing?.Invoke(props);
                    var members = RentObjectEntries(props, info, out var count);
                    try { for (var i = 0; i < count; i++) entries.Add(members[i]); }
                    finally { ReturnObjectEntries(members, count); }
                }
                else
                    throw new ArgumentException("Broadcast props must be an object or a string-keyed dictionary.", nameof(props));
            }
            var writer = resolver.Begin(buffer, false, default, "", false, context.RequestServices, context.RequestAborted, broadcast: true);
            await resolver.WritePropsAsync(entries);
            if (props is not IEnumerable<KeyValuePair<string, object?>>)
                SerializerOptions.GetTypeInfo(props.GetType()).OnSerialized?.Invoke(props);
            writer.Flush();
            return JsonElement.Parse(buffer.WrittenMemory.Span); // owns its data: the pooled buffer is reused after this returns
        }
        finally
        {
            _propsWriters.Return(resolver);
            EntryLists.Return(entries);
        }
    }

    /// <summary>
    /// Resolves the props and writes the whole page object. With <paramref name="htmlSafe"/> the JSON can be embedded
    /// in a <c>&lt;script&gt;</c> element as-is. The caller disposes the returned buffer.
    /// </summary>
    [System.Runtime.CompilerServices.AsyncMethodBuilder(typeof(System.Runtime.CompilerServices.PoolingAsyncValueTaskMethodBuilder<>))]
    public async ValueTask<PooledBufferWriter> WritePageAsync(HttpContext httpContext, string component, object? props, InertiaRequest request, bool htmlSafe)
    {
        _hints.TryGetValue(component, out var hints);
        var partial = request.IsInertia && string.Equals(request.PartialComponent, component, StringComparison.Ordinal);
        var buffer = new PooledBufferWriter(hints?.Capacity(partial) ?? MinPageCapacity, deferOversized: true);
        var pooledEntries = EntryLists.Get();
        List<PropEntry>? unpacked = null;
        var propsWriter = _propsWriters.Get();
        try
        {
            httpContext.RequestAborted.ThrowIfCancellationRequested();
            var rootInfo = props is not null and not IEnumerable<KeyValuePair<string, object?>>
                ? SerializerOptions.GetTypeInfo(props.GetType()) : null;
            var feature = httpContext.Features.Get<InertiaFeature>();
            // The props writer filters on the partial headers alone (X-Inertia is not required), so skipping factories follows the same rule.
            var filtered = string.Equals(request.PartialComponent, component, StringComparison.Ordinal);
            var onlyIndexed = filtered && propsWriter.IndexOnly(request.Only);
            var capture = DevToolsRecorder.Recording ? httpContext.Features.Get<DevToolsCapture>() : null;
            var metrics = Metrics.PropWorkEnabled ? propsWriter.StartMetrics(Options.Mount) : null;
            var entries = BuildProps(httpContext, feature, props, request, pooledEntries, filtered, onlyIndexed ? propsWriter : null, capture, metrics,
                out var sharedCount, out var hasDotKey, out var defaultShares);
            if (hasDotKey)
            {
                // Keep the original list for shared-key metadata, including when unpacking fails.
                unpacked = EntryLists.Get();
                UnpackDotProps(entries, unpacked);
                entries = unpacked;
            }

            // A component runs the planning walk until a render shows it has no Parallel() props and no cached props on a store that
            // answers later, and again once a render meets one.
            var plan = (InertiaProp.ParallelUsed || Caching.SawPendingRead || Caching.Store is IInertiaBulkPropStore) && hints?.UsesParallel != false;
            var writer = propsWriter.Begin(buffer, htmlSafe, request, component, plan, httpContext.RequestServices, httpContext.RequestAborted,
                capture: capture,
                // A prewarmed page is done only when its values are stored.
                deferred: Caching.Deferred is { } deferred && httpContext.Features.Get<InertiaPrewarmFeature>() is null ? deferred : null);

            var sensitive = feature?.Sensitive == true;
            propsWriter.Sensitive = sensitive;
            propsWriter.Held = sensitive ? null : HeldPropsOf(httpContext, request);
            writer.WriteStartObject();
            writer.WriteString(ComponentName, component);
            writer.WritePropertyName(PropsName);
            await propsWriter.WritePropsAsync(entries);
            propsWriter.ScheduleRefreshes(httpContext);
            rootInfo?.OnSerialized?.Invoke(props!);
            feature = httpContext.Features.Get<InertiaFeature>();
            if (Options.UrlResolver is { } resolveUrl)
            {
                writer.WriteString(UrlName, resolveUrl(httpContext));
            }
            else
            {
                writer.WritePropertyName(UrlName);
                WriteUrl(writer, httpContext.Request);
            }

            var version = feature?.OldVersion ?? _versionProvider.GetVersion(httpContext);
            writer.WriteString(VersionName, version);
            propsWriter.WriteMetadata(pooledEntries, Options.ExposeSharedPropKeys ? sharedCount : 0, defaultShares);

            if (propsWriter.Held?.ResponseTags is { } tags) httpContext.Inertia().PropTags = tags;
            if (!sensitive && Options.FetchDeferredPropsEarly && !request.IsInertia && HttpMethods.IsGet(httpContext.Request.Method)
                && propsWriter.DeferredGroups() is { } groups)
            {
                if (Options.AllowEarlyFetch is { } allow)
                {
                    for (var i = groups.Count - 1; i >= 0; i--)
                        if (!allow(httpContext, groups[i])) groups.RemoveAt(i);
                }
                if (groups.Count > 0) httpContext.Inertia().EarlyFetch = new EarlyFetch(component, version, groups, propsWriter.EarlyOnceKeys);
            }

            if (PreserveBigIntegers)
            {
                writer.WriteBoolean(PreserveBigIntegersName, true);
            }

            if (feature?.HistoryCleared == true)
            {
                writer.WriteBoolean(ClearHistoryName, true);
            }

            if (sensitive || (feature?.HistoryEncrypted ?? Options.EncryptHistory))
            {
                writer.WriteBoolean(EncryptHistoryName, true);
            }

            if (feature?.FlashData is { Count: > 0 } flash)
            {
                writer.WriteStartObject(FlashName);
                foreach (var (key, value) in flash)
                {
                    writer.WritePropertyName(key);
                    WritePlainValue(writer, value);
                }

                writer.WriteEndObject();
            }

            if (feature?.FragmentPreserved == true)
            {
                writer.WriteBoolean(PreserveFragmentName, true);
            }

            writer.WriteEndObject();
            writer.Flush();
            if (htmlSafe) buffer.EscapeHtmlScriptData();
            if (capture is not null)
            {
                capture.Partial = filtered;
                capture.Measure(buffer.WrittenMemory.Span);
            }

            metrics?.Flush();
            RecordHints(component, hints, buffer, partial, propsWriter.SawParallel);
            return buffer;
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
        finally
        {
            _propsWriters.Return(propsWriter);
            EntryLists.Return(pooledEntries);
            if (unpacked is not null) EntryLists.Return(unpacked);
        }
    }

    // Null when the client helper did not ask, and where one stored response answers many clients (output caching) or the helper cannot
    // read the values (big integers).
    private HeldProps? HeldPropsOf(HttpContext httpContext, InertiaRequest request) =>
        request.IsInertia && httpContext.Request.Headers[InertiaHeaders.HeldProps] is [{ Length: > 0 } held]
        && !PreserveBigIntegers && !Options.PreserveBigIntegers
        && httpContext.Features.Get<IOutputCacheFeature>()?.Context is not ({ AllowCacheStorage: true } or { AllowCacheLookup: true })
            ? new HeldProps(held, this) : null;

    private SentLists? _sentLists;

    /// <summary>The lists sent lately, for <see cref="InertiaProp.SendChangedRows"/>; made by the first prop that uses it.</summary>
    internal SentLists SentLists => _sentLists ?? Interlocked.CompareExchange(ref _sentLists, new SentLists(Options.Props.ChangedRowsMaxBytes, TimeProvider, Metrics), null) ?? _sentLists;

    public void Dispose() => _sentLists?.Dispose();

    /// <summary>The current asset version for <paramref name="httpContext"/>.</summary>
    internal string Version(HttpContext httpContext) => _versionProvider.GetVersion(httpContext);

    /// <summary>The initial page buffer size for <paramref name="component"/>: the recent page size plus headroom, at least 4 KiB.</summary>
    internal int InitialCapacity(string component, bool partial = false) =>
        _hints.TryGetValue(component, out var hints) ? hints.Capacity(partial) : MinPageCapacity;

    /// <summary>Whether renders of <paramref name="component"/> run the planning walk; null before its first render.</summary>
    internal bool? UsesParallel(string component) => _hints.TryGetValue(component, out var hints) ? hints.UsesParallel : null;

    // The page buffer grows to a larger page at once (so a large page is not copied through every doubling of a 4 KiB buffer on each
    // render) and shrinks back gradually, so one unusually large render does not pin a large buffer for the component. A component that
    // met a Parallel() prop keeps planning: a partial reload that filters the prop out does not turn it off. Bounded per component
    // count and size; components are developer-chosen names. A race between two renders only loses one of their updates.
    private void RecordHints(string component, ComponentHints? hints, PooledBufferWriter buffer, bool partial, bool sawParallel)
    {
        var written = buffer.WrittenMemory.Length;
        var target = (int)Math.Clamp(written + (long)written / 8, MinPageCapacity, MaxPageCapacityHint);
        // Keep the remaining writer headroom near the boundary, where an exactly fitting page can still need another span.
        if (!buffer.RequestedSpaceBeyondPool && written <= PooledBufferWriter.MaxPooledLength - MinPageCapacity)
            target = Math.Min(target, PooledBufferWriter.MaxPooledLength);
        if (hints is null)
        {
            if (Volatile.Read(ref _hintCount) < MaxComponentHints && _hints.TryAdd(component, new ComponentHints(target, partial, sawParallel)))
            {
                Interlocked.Increment(ref _hintCount);
            }

            return;
        }

        var capacity = hints.Capacity(partial);
        var next = target >= capacity ? target : capacity - Math.Max(1, (capacity - target) / 4);
        if (next != capacity)
        {
            if (partial) hints.PartialCapacity = next;
            else hints.FullCapacity = next;
        }

        if (sawParallel && !hints.UsesParallel)
        {
            hints.UsesParallel = true;
        }
    }

    // The url as segments of one JSON string, so path base, path and query are not concatenated first.
    private static void WriteUrl(Utf8JsonWriter writer, HttpRequest request)
    {
        var pathBase = request.PathBase.ToUriComponent();
        var path = request.Path.ToUriComponent();
        var query = request.QueryString.ToUriComponent();
        // "GET //evil.example/x" would put a protocol-relative URL in the page: the client would treat it as another host's. One leading
        // slash is kept (the absolute form the version 409 uses would put the Host header in a cacheable page instead).
        if (pathBase.Length == 0 && path.StartsWith("//", StringComparison.Ordinal)) path = "/" + path.TrimStart('/');
        if (pathBase.Length == 0 && query.Length == 0)
        {
            writer.WriteStringValue(path.Length == 0 ? "/" : path);
            return;
        }

        writer.WriteStringValueSegment(pathBase, isFinalSegment: false);
        writer.WriteStringValueSegment(path, isFinalSegment: false);
        writer.WriteStringValueSegment(query, isFinalSegment: true);
    }

    /// <summary>What earlier renders of a component showed: how large its page is, and whether it has Parallel() props.</summary>
    private sealed class ComponentHints(int pageCapacity, bool partial, bool usesParallel)
    {
        public volatile int FullCapacity = partial ? MinPageCapacity : pageCapacity;

        public volatile int PartialCapacity = partial ? pageCapacity : MinPageCapacity;

        public volatile bool UsesParallel = usesParallel;

        public int Capacity(bool partial) => partial ? PartialCapacity : FullCapacity;
    }

    private sealed class PropsWriterPolicy(InertiaPageWriter owner) : PooledObjectPolicy<PropsWriter>
    {
        public override PropsWriter Create() => new(owner);

        public override bool Return(PropsWriter writer)
        {
            writer.Clear();
            return true;
        }
    }

    /// <summary>Whether values of <paramref name="type"/> can hold props and must be walked instead of serialized in one call.</summary>
    public bool ContainsProps(Type type) =>
        _containsProps.GetOrAdd(type, static (t, self) => self.ComputeContainsProps(t, []), this);

    /// <summary>
    /// The type's metadata and <see cref="ContainsProps"/> in one cached lookup, for the render path: the public
    /// <see cref="JsonSerializerOptions.GetTypeInfo"/> validates the type on every call before reaching its own cache.
    /// </summary>
    public (JsonTypeInfo Info, bool ContainsProps) TypeEntry(Type type)
    {
        // The common leaf types skip the dictionary lookup; they never hold props.
        if (type == typeof(string)) return (_stringInfo ??= LookupType(type).Info, false);
        if (type == typeof(int)) return (_int32Info ??= LookupType(type).Info, false);
        if (type == typeof(bool)) return (_booleanInfo ??= LookupType(type).Info, false);
        if (type == typeof(long)) return (_int64Info ??= LookupType(type).Info, false);
        if (type == typeof(double)) return (_doubleInfo ??= LookupType(type).Info, false);
        return LookupType(type);
    }

    private JsonTypeInfo? _stringInfo, _int32Info, _booleanInfo, _int64Info, _doubleInfo;

    private (JsonTypeInfo Info, bool ContainsProps) LookupType(Type type) =>
        _types.GetOrAdd(type, static (t, self) =>
        {
            var info = self.SerializerOptions.GetTypeInfo(t);
            var containsProps = self.ContainsProps(t);
            // A value that cannot hold props is serialized whole: through the app's generated context when the output is the same, so
            // System.Text.Json can use the generated serialization code instead of its metadata converters.
            if (!containsProps && self.GeneratedInfo(t) is { } generated && self.HasPlainNames(info, [])
                && !(self.PreserveBigIntegers && self.MayHoldBigIntegers(info, [])))
            {
                info = generated;
            }

            return (info, containsProps);
        }, this);

    /// <summary>
    /// Whether an object whose type can hold props holds none right now: every member that could hold one is null or a plain value
    /// (not a prop, a props dictionary, a <see cref="JsonElement"/> or a <see cref="JsonNode"/>). Such an object is serialized whole.
    /// </summary>
    internal bool HoldsNoProps(object value, JsonTypeInfo info) => info.PolymorphismOptions is null && HoldsNoProps(value, PropSlots(info));

    /// <summary>The members of a non-polymorphic object type that could hold a prop, for <see cref="HoldsNoProps(object, JsonPropertyInfo[])"/>.</summary>
    internal JsonPropertyInfo[] PropSlots(JsonTypeInfo info) => _propSlots.GetOrAdd(info.Type, static (_, state) =>
        [.. state.info.Properties.Where(p => p.Get is not null && state.self.ContainsProps(p.PropertyType))], (self: this, info));

    internal bool HoldsNoProps(object value, JsonPropertyInfo[] slots)
    {
        foreach (var property in slots)
        {
            var slot = property.Get!(value);
            if (slot is JsonElement or JsonNode || (slot is not null and not string && ContainsProps(slot.GetType()))) return false;
        }

        return true;
    }

    // The source-generated contexts that lead the app's resolver chain, each with whether Inertia's options would write exactly what the
    // context's own options write: the settings that change the output are the same. The encoders differ, but values go through the
    // writer's encoder either way; names are checked per type by HasPlainNames. A later resolver that is not a context ends the list,
    // since it may supply any type. ASP.NET Core's AddProblemDetails() (also called by AddValidation() and AddInertiaErrorPages())
    // inserts its own context first, so a type is matched against the first context that knows it, not against the first context.
    private static (JsonSerializerContext, bool)[] GeneratedContexts(JsonSerializerOptions source)
    {
        var contexts = new List<(JsonSerializerContext, bool)>();
        foreach (var resolver in source.TypeInfoResolverChain)
        {
            if (resolver is not JsonSerializerContext context) break;
            contexts.Add((context, WritesTheSame(source, context.Options)));
        }

        return [.. contexts];
    }

    // The type's generated metadata when the first leading context that knows the type writes what Inertia's options would.
    private JsonTypeInfo? GeneratedInfo(Type type)
    {
        foreach (var (context, matches) in _generated)
        {
            if (context.GetTypeInfo(type) is { } info) return matches ? info : null;
        }

        return null;
    }

    private static bool WritesTheSame(JsonSerializerOptions source, JsonSerializerOptions generated)
    {
        // AllowReadingFromString only changes reading: Web options have it and a context declared with a camelCase policy alone does not.
        const JsonNumberHandling written = JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowNamedFloatingPointLiterals;
#pragma warning disable SYSLIB0020 // IgnoreNullValues is obsolete but still changes the output.
        return source.Converters.Count == 0 && generated.Converters.Count == 0
            && source.IgnoreNullValues == generated.IgnoreNullValues
#pragma warning restore SYSLIB0020
            && (source.NumberHandling & written) == (generated.NumberHandling & written)
            && source.ReferenceHandler is null && generated.ReferenceHandler is null
            && source.DefaultIgnoreCondition == generated.DefaultIgnoreCondition
            && source.RespectNullableAnnotations == generated.RespectNullableAnnotations
            && source.IgnoreReadOnlyFields == generated.IgnoreReadOnlyFields
            && source.IgnoreReadOnlyProperties == generated.IgnoreReadOnlyProperties
            && source.IncludeFields == generated.IncludeFields
            && source.PropertyNamingPolicy == generated.PropertyNamingPolicy
            && source.DictionaryKeyPolicy == generated.DictionaryKeyPolicy
            && source.MaxDepth == generated.MaxDepth;
    }

    // Generated code writes property names pre-encoded with the default encoder; Inertia's encoder writes them differently only for
    // characters outside letters, digits, '_', '-', '.' and '$'. Polymorphic types carry a discriminator encoded the same way.
    private bool HasPlainNames(JsonTypeInfo info, HashSet<Type> visiting)
    {
        if (!visiting.Add(info.Type) || info.Kind == JsonTypeInfoKind.None) return true;
        if (info.PolymorphismOptions is not null) return false;
        foreach (var property in info.Properties)
        {
            foreach (var c in property.Name)
            {
                if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or '.' or '$')) return false;
            }

            if (!HasPlainNames(SerializerOptions.GetTypeInfo(property.PropertyType), visiting)) return false;
        }

        return info.ElementType is not { } element || HasPlainNames(SerializerOptions.GetTypeInfo(element), visiting);
    }

    // With PreserveBigIntegers, Inertia's options add converters the generated code does not use: for the 64-bit and larger integers, and
    // for the values that can hold one. A type whose members can hold none of them writes the same through the generated context. A
    // custom converter may write members through the options, so any type with one is treated as holding them.
    private bool MayHoldBigIntegers(JsonTypeInfo info, HashSet<Type> visiting)
    {
        var type = Nullable.GetUnderlyingType(info.Type) ?? info.Type;
        if (type == typeof(long) || type == typeof(ulong) || type == typeof(Int128) || type == typeof(UInt128) || type == typeof(BigInteger)
            || type == typeof(object) || type == typeof(JsonElement) || typeof(JsonNode).IsAssignableFrom(type))
        {
            return true;
        }

        if (!visiting.Add(type)) return false;
        if (info.PolymorphismOptions is not null || info.Converter.GetType().Assembly != typeof(JsonSerializer).Assembly) return true;
        foreach (var property in info.Properties)
        {
            if (property.CustomConverter is not null || MayHoldBigIntegers(SerializerOptions.GetTypeInfo(property.PropertyType), visiting)) return true;
        }

        return (info.ElementType is { } element && MayHoldBigIntegers(SerializerOptions.GetTypeInfo(element), visiting))
            || (info.KeyType is { } key && MayHoldBigIntegers(SerializerOptions.GetTypeInfo(key), visiting));
    }

    /// <summary>Reads a POCO property the way System.Text.Json would write it.</summary>
    public bool TryGetPropertyValue(JsonPropertyInfo property, object target, out object? value)
    {
        value = null;
        if (property.Get is null)
        {
            return false;
        }

        value = property.Get(target);
        if (property.ShouldSerialize is { } shouldSerialize)
        {
            return shouldSerialize(target, value);
        }

        if (property.IsExtensionData) return true;
        return SerializerOptions.DefaultIgnoreCondition switch
        {
            JsonIgnoreCondition.WhenWritingNull => value is not null,
            JsonIgnoreCondition.WhenWritingDefault => value is not null && (!property.PropertyType.IsValueType || Nullable.GetUnderlyingType(property.PropertyType) is not null
                || !value.Equals(_defaultValues.GetOrAdd(property.PropertyType, CreateDefaultValue))),
            _ => true,
        };
    }

    [UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Only boxed value types already present in registered JSON metadata are used; creating their zero value does not call a constructor.")]
    private static object CreateDefaultValue(Type type) => RuntimeHelpers.GetUninitializedObject(type);

    // Keep the member's converter/number handling using the application's existing type resolver.
    internal readonly record struct PropertyValue(JsonTypeInfo TypeInfo, object? Value);

    private JsonTypeInfo PropertyTypeInfo(JsonPropertyInfo property, JsonNumberHandling? handling) =>
        _propertySerializers.GetOrAdd((property, handling),
            static (key, self) => self.MemberOptions(key.Property.CustomConverter, key.Handling).GetTypeInfo(key.Property.PropertyType), this);

    // One options instance (with its own metadata cache) per converter instance and number handling, not per member: every member
    // that only differs by [JsonNumberHandling] shares one. Converters are compared by instance, since two instances of one converter
    // type can be configured differently (custom JsonConverterAttribute subclasses).
    private JsonSerializerOptions MemberOptions(JsonConverter? converter, JsonNumberHandling? handling) =>
        _memberOptions.GetOrAdd((converter, handling), static (key, self) =>
        {
            var options = new JsonSerializerOptions(self.SerializerOptions)
            {
                NumberHandling = key.Handling ?? self.SerializerOptions.NumberHandling,
            };
            if (key.Converter is { } converter)
            {
                options.Converters.Insert(0, converter);
            }

            options.MakeReadOnly();
            return options;
        }, this);

    /// <summary>The number of member serializer options created (for tests).</summary>
    internal int MemberOptionsCount => _memberOptions.Count;

    /// <summary>
    /// The members of a typed object as System.Text.Json would write them, in a pooled array (no enumerator per object).
    /// Hand the array back with <see cref="ReturnObjectEntries"/>.
    /// </summary>
    public PropEntry[] RentObjectEntries(object target, JsonTypeInfo info, out int count)
    {
        var entries = ArrayPool<PropEntry>.Shared.Rent(Math.Max(info.Properties.Count, 1));
        count = 0;
        for (var i = 0; i < info.Properties.Count; i++)
        {
            var property = info.Properties[i];
            if (!TryGetPropertyValue(property, target, out var value))
            {
                continue;
            }
            if (property.IsExtensionData)
            {
                if (value is null)
                {
                    continue;
                }
                // Extension keys are literal JSON names: DictionaryKeyPolicy must not rename them.
                if (value is IEnumerable<KeyValuePair<string, object?>> objects)
                {
                    foreach (var entry in objects) Add(ref entries, ref count, new(entry.Key, entry.Value, typeof(object)));
                }
                else if (value is IEnumerable<KeyValuePair<string, JsonElement>> elements)
                {
                    foreach (var entry in elements) Add(ref entries, ref count, new(entry.Key, entry.Value, typeof(JsonElement)));
                }
                else if (value is JsonObject nodes)
                {
                    foreach (var entry in nodes) Add(ref entries, ref count, new(entry.Key, entry.Value, typeof(JsonNode)));
                }
            }
            else
            {
                var handling = property.NumberHandling ?? info.NumberHandling;
                var serializer = value is not InertiaProp && (property.CustomConverter is not null || (handling is not null && !ContainsProps(property.PropertyType)))
                    ? PropertyTypeInfo(property, handling) : null;
                Add(ref entries, ref count, new(property.Name, value, property.PropertyType, serializer));
            }
        }

        return entries;

        static void Add(ref PropEntry[] entries, ref int count, PropEntry entry)
        {
            if (count == entries.Length)
            {
                var bigger = ArrayPool<PropEntry>.Shared.Rent(entries.Length * 2);
                entries.AsSpan(0, count).CopyTo(bigger);
                ReturnObjectEntries(entries, count);
                entries = bigger;
            }

            entries[count++] = entry;
        }
    }

    /// <summary>Clears the references in an array from <see cref="RentObjectEntries"/> and returns it to the pool.</summary>
    public static void ReturnObjectEntries(PropEntry[] entries, int count)
    {
        entries.AsSpan(0, count).Clear();
        ArrayPool<PropEntry>.Shared.Return(entries);
    }

    // errors (always), then option shares, then request shares, then page props; later keys override earlier ones in place, so the
    // first sharedProps entries are the shared ones. Synchronous, so the Set local function captures its locals in a stack struct
    // instead of a heap closure.
    private List<PropEntry> BuildProps(HttpContext httpContext, InertiaFeature? feature, object? props, InertiaRequest request, List<PropEntry> entries, bool partial, PropsWriter? onlyIndex,
        DevToolsCapture? capture, PropWorkMetrics? metrics, out int sharedProps, out bool dotKeys, out bool defaultShares)
    {
        var propCount = props switch
        {
            ICollection<KeyValuePair<string, object?>> collection => collection.Count,
            IReadOnlyCollection<KeyValuePair<string, object?>> collection => collection.Count,
            _ => 16,
        };
        var sharedCapacity = 1 + Options.SharedProps.Count + (feature?.SharedProps?.Count ?? 0);

        // Page props come from one dictionary or object, so their keys are unique: a key can only collide with an earlier
        // errors/shared entry. Measurements favor indexing only for large pages with dozens of shared keys.
        Dictionary<string, int>? sharedPositions = sharedCapacity >= 32 && propCount >= 200 ? new(sharedCapacity, StringComparer.Ordinal) : null;
        var sharedCount = 0;
        var hasDotKey = false;
        var sharedMask = 0UL; // one bit per shared key's length and end characters: most page keys skip the scan below
        // An "only" partial reload of a few props writes few page props: a plain value whose top-level key is not requested is never
        // written (only an InertiaProp can be Always), so it is not listed at all. Shared props stay, since sharedProps names them, and so
        // does a page value that replaces a shared one. Above MaxOnlySkipKeys a scan of the list costs more than listing the prop; a list
        // indexed by top-level segment (onlyIndex) is tested with one lookup at any length.
        var skipOnly = partial && request.Only is { Length: > 0 } only && (onlyIndex is not null || only.Length <= MaxOnlySkipKeys) ? only : null;
        // Reserve for the keys we expect to list; extra Always and dotted entries can grow the list as needed.
        entries.EnsureCapacity(sharedCapacity + (skipOnly is null ? propCount : Math.Min(propCount, skipOnly.Length)));

        Dictionary<string, object?>? optionKeys = null, requestKeys = null;
        void Set(string key, object? value, Type type, bool shared, JsonTypeInfo? serializer = null, bool unique = false)
        {
            var position = -1;
            // Wide pages with many shared keys use the dictionary instead: no mask bit to compute.
            var bit = sharedPositions is null ? 1UL << ((key.Length * 31 + (key.Length == 0 ? 0 : key[0] + key[^1] * 7)) & 63) : 0;
            if (sharedPositions is not null)
            {
                if (!sharedPositions.TryGetValue(key, out position)) position = -1;
            }
            else if (unique)
            {
                // Option shares come from one dictionary: only the errors entry can have the same key.
                if (string.Equals(entries[0].Key, key, StringComparison.Ordinal)) position = 0;
            }
            else if ((sharedMask & bit) != 0 && (sharedCount <= 8 || shared || key == "errors" || key == Options.Head.PropName
                || (optionKeys?.ContainsKey(key) ?? false) || (requestKeys?.ContainsKey(key) ?? false)))
            {
                for (var i = 0; i < sharedCount; i++)
                {
                    if (string.Equals(entries[i].Key, key, StringComparison.Ordinal))
                    {
                        position = i;
                        break;
                    }
                }
            }

            // A dotted key can replace part of an Always parent when the page is unpacked: it is never skipped here.
            if (position < 0 && skipOnly is not null && !shared && value is not InertiaProp { IsAlways: true } && !key.AsSpan().Contains('.')
                && !(onlyIndex?.OnlyNamesTop(key) ?? OnlyRequests(skipOnly, key)))
            {
                capture?.Skip(key, value as InertiaProp, "only");
                metrics?.Excluded(value as InertiaProp, "only");
                return;
            }

            if (position >= 0)
            {
                entries[position] = new PropEntry(key, value, type, serializer);
            }
            else
            {
                entries.Add(new PropEntry(key, value, type, serializer));
                if (shared)
                {
                    sharedPositions?.Add(key, entries.Count - 1);
                    sharedCount++;
                    sharedMask |= bit;
                }
            }

            hasDotKey |= key.AsSpan().Contains('.');
        }

        Set("errors", NoErrors, typeof(object), shared: true);

        object? SharedFactory(string key, Func<HttpContext, object?> factory, bool skip) =>
            metrics is not null ? metrics.Shared(key, capture, factory, httpContext, skip)
            : capture is null ? skip ? null : factory(httpContext) : capture.Shared(key, factory, httpContext, skip);

        feature = httpContext.Features.Get<InertiaFeature>();
        if (feature is { OmitSharedData: true }) feature.HeadHtml = null;
        if (feature is not { SharedDefaultsCleared: true } and not { OmitSharedData: true })
        {
            var skipUnrequested = partial && Options.Props.SkipUnrequestedSharedFactories;
            optionKeys = Options.SharedProps;
            var aborted = httpContext.RequestAborted;
            foreach (var (key, value) in Options.SharedProps)
            {
                aborted.ThrowIfCancellationRequested();
                // A skipped factory keeps its key, so sharedProps still lists it; the partial filter drops the null value.
                Set(key, value is Func<HttpContext, object?> factory ? SharedFactory(key, factory, skipUnrequested && !Requested(key, request)) : value,
                    typeof(object), shared: true, unique: true);
            }
        }

        // The shared keys so far are errors and the option shares, in a fixed order: unless a request share or the head adds a key below,
        // the sharedProps list can be written from a cache (an override keeps its key and position).
        var optionShareCount = optionKeys is null ? -1 : sharedCount;

        // A configured factory can create request shares or errors while it runs.
        feature = httpContext.Features.Get<InertiaFeature>();
        if (ReferenceEquals(entries[0].Value, NoErrors) && feature?.Errors is { Count: > 0 } bags)
            Set("errors", Inertia.Always(ErrorsResolver.Resolve(bags, Options.WithAllErrors, request.ErrorBag)), typeof(object), shared: true);
        if (feature is not { OmitSharedData: true } && feature?.SharedProps is { } requestShared)
        {
            requestKeys = requestShared;
            foreach (var (key, value) in requestShared)
            {
                var resolved = value is InertiaLazyEndpointShare lazy
                    ? SharedFactory(key, lazy.Factory, partial && !Requested(key, request))
                    : value;
                Set(key, resolved, typeof(object), shared: true);
            }
        }

        if (feature is not { OmitSharedData: true } && feature?.HeadOrNull is { IsEmpty: false } head)
        {
            feature.HeadHtml = head.ToHtml(Options.Head.TitleTemplate);
            Set(Options.Head.PropName, Inertia.Always(feature.HeadHtml), typeof(object), shared: true);
        }

        switch (props)
        {
            case null:
                break;
            case Dictionary<string, object?> dictionary: // InertiaProps: struct enumerator, no boxing
                foreach (var (key, value) in dictionary)
                {
                    Set(key, value, typeof(object), shared: false);
                }

                break;
            case IReadOnlyDictionary<string, object?> dictionary:
                foreach (var (key, value) in dictionary)
                {
                    Set(key, value, typeof(object), shared: false);
                }

                break;
            case IDictionary<string, object?> dictionary:
                foreach (var (key, value) in dictionary)
                {
                    Set(key, value, typeof(object), shared: false);
                }

                break;
            default:
                var info = SerializerOptions.GetTypeInfo(props.GetType());
                if (info.Kind != JsonTypeInfoKind.Object)
                {
                    throw new InvalidOperationException($"Page props must be a dictionary or an object with properties, not '{info.Type}'.");
                }

                info.OnSerializing?.Invoke(props);
                var members = RentObjectEntries(props, info, out var count);
                try
                {
                    for (var i = 0; i < count; i++)
                    {
                        Set(members[i].Key, members[i].Value, members[i].Type, shared: false, members[i].Serializer);
                    }
                }
                finally
                {
                    ReturnObjectEntries(members, count);
                }

                break;
        }

        sharedProps = sharedCount;
        dotKeys = hasDotKey;
        defaultShares = sharedCount == optionShareCount;
        return entries;
    }

    // The most "only" keys for which BuildProps skips unrequested plain page props. Measured: 8 keys still win on a 20-prop page
    // (-7% instructions); 16 of 20 and 50 of 100 cost 7% more than listing every prop.
    private const int MaxOnlySkipKeys = 8;

    // Whether an "only" list names the (undotted) key or a path below it: the props writer's own test at that segment.
    private static bool OnlyRequests(string[] only, string key) => PropsWriter.MatchesAny(only, key) || PropsWriter.LeadsToAny(only, key);

    // Whether a partial reload can include the top-level key: conservative, so a factory that might be needed still runs.
    private static bool Requested(string key, InertiaRequest request)
    {
        var top = TopSegment(key);
        if (request.Except is { } except)
        {
            foreach (var path in except)
            {
                if (string.Equals(path, key, StringComparison.Ordinal) || top.SequenceEqual(path)) return false;
            }
        }

        if (request.Only is not { } only) return true;
        foreach (var path in only)
        {
            if (top.SequenceEqual(TopSegment(path))) return true;
        }

        return false;

        static ReadOnlySpan<char> TopSegment(string path) => path.AsSpan(0, path.IndexOf('.') is var dot and >= 0 ? dot : path.Length);
    }

    // Top-level "a.b.c" keys become nested objects (Laravel unpackDotProps). Nested dictionaries are copied, never mutated.
    private static void UnpackDotProps(List<PropEntry> entries, List<PropEntry> result)
    {
        // Small pages scan the list (no dictionary per render); a later duplicate key wins either way.
        var positions = entries.Count > LinearScanLimit ? new Dictionary<string, int>(StringComparer.Ordinal) : null;
        foreach (var entry in entries)
        {
            if (!entry.Key.AsSpan().Contains('.'))
            {
                if (positions is not null) positions[entry.Key] = result.Count;
                result.Add(entry);
            }
        }

        var owned = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var entry in entries)
        {
            var dot = entry.Key.IndexOf('.');
            if (dot < 0) continue;

            var name = entry.Key.AsSpan(0, dot);
            var position = -1;
            if (positions is null) position = Find(result, name);
            else if (!positions.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out position)) position = -1;
            if (position < 0)
            {
                position = result.Count;
                var key = name.ToString();
                if (positions is not null) positions[key] = position;
                result.Add(new PropEntry(key, null, typeof(object)));
            }

            // The errors prop stays Always (props.errors is always present): dot keys below it are set on a copy of its errors,
            // so a partial reload still sends errors and validation errors are kept (deviation 19). Other parents follow Laravel.
            var root = result[position].Key;
            if (root == "errors" && result[position].Value is InertiaProp { IsAlways: true } errors && errors.TryGetValue(out var current))
            {
                var merged = ToTraversable(current, owned);
                result[position] = new PropEntry(root, ReferenceEquals(merged, current) ? errors : Inertia.Always(merged), typeof(object));
                Assign(merged, entry.Key, dot + 1, DotValue(entry), owned);
                continue;
            }

            var top = ToTraversable(DotValue(result[position]), owned);
            result[position] = new PropEntry(root, top, typeof(object));
            Assign(top, entry.Key, dot + 1, DotValue(entry), owned);
        }

        static int Find(List<PropEntry> list, ReadOnlySpan<char> key)
        {
            for (var i = list.Count - 1; i >= 0; i--)
            {
                if (key.SequenceEqual(list[i].Key)) return i;
            }

            return -1;
        }

        // Dotted paths keep the wrapper because dictionaries do not carry member serializer metadata.
        static object? DotValue(PropEntry entry) => entry.Serializer is { } serializer ? new PropertyValue(serializer, entry.Value) : entry.Value;
    }

    // Keep the original path for lazy replay. Only new dictionary keys need their own strings.
    private static void Assign(object container, string path, int start, object? value, HashSet<object> owned)
    {
        while (true)
        {
            if (container is LazyDotObject lazy)
            {
                lazy.Add(path, start, value);
                return;
            }

            var parent = ((InertiaProps)container).GetAlternateLookup<ReadOnlySpan<char>>();
            var dot = path.IndexOf('.', start);
            if (dot < 0)
            {
                parent[path.AsSpan(start)] = value;
                return;
            }

            var key = path.AsSpan(start, dot - start);
            parent.TryGetValue(key, out var existing);
            container = ToTraversable(existing, owned);
            if (!ReferenceEquals(container, existing)) parent[key] = container;
            start = dot + 1;
        }
    }

    // Laravel's ensurePathIsTraversable: owned objects are reused, plain lazy props (closures there) become lazy objects that
    // resolve only when their path is part of the response (deviation 7), dictionaries are copied, anything else is replaced by an
    // empty object.
    private static object ToTraversable(object? value, HashSet<object> owned)
    {
        if (value is LazyDotObject || (value is InertiaProps props && owned.Contains(props)))
        {
            return value;
        }

        return value is InertiaProp { Load: PropLoad.Eager, IsAlways: false, IsOnce: false, IsMerge: false, ShouldRescue: false } plain
            ? new LazyDotObject(plain)
            : CopyObject(value, owned);
    }

    private static InertiaProps CopyObject(object? value, HashSet<object> owned)
    {
        var copy = new InertiaProps();
        owned.Add(copy);
        switch (value)
        {
            case IReadOnlyDictionary<string, object?> dictionary:
                foreach (var (key, item) in dictionary)
                {
                    copy[key] = item;
                }

                break;
            case IDictionary<string, object?> dictionary:
                foreach (var (key, item) in dictionary)
                {
                    copy[key] = item;
                }

                break;
        }

        return copy;
    }

    /// <summary>
    /// A plain lazy prop with dot keys below it. <see cref="PropsWriter"/> resolves <see cref="Source"/> only when this path is part of
    /// the response, then <see cref="Apply"/> sets the dot keys on a copy of its value, in the order they were unpacked.
    /// </summary>
    internal sealed class LazyDotObject(InertiaProp source)
    {
        private readonly List<(string Path, int Start, object? Value)> _assignments = [];

        public InertiaProp Source { get; } = source;

        public void Add(string path, int start, object? value) => _assignments.Add((path, start, value));

        // The caller owns the JsonDocument until the awaited write of this overlay has completed.
        public InertiaProps ApplyCached(JsonElement value, Func<string, bool>? include = null)
        {
            var owned = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var root = CopyCachedObject(value, include);
            owned.Add(root);
            foreach (var (path, start, item) in _assignments)
                Assign(root, path, start, item, owned);
            return root;
        }

        private InertiaProps CopyCachedObject(JsonElement value, Func<string, bool>? include = null)
        {
            var result = new InertiaProps();
            if (value.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in value.EnumerateObject())
                {
                    var name = property.Name;
                    if (include is not null && property.Value.ValueKind == JsonValueKind.Object
                        && !include(name) && !HasAssignment(name)) continue;
                    result[name] = property.Value.ValueKind == JsonValueKind.Object
                        ? CopyCachedObject(property.Value) : property.Value;
                }
            }

            return result;
        }

        private bool HasAssignment(string name)
        {
            foreach (var (path, start, _) in _assignments)
            {
                var rest = path.AsSpan(start);
                if (rest.StartsWith(name, StringComparison.Ordinal) && (rest.Length == name.Length || rest[name.Length] == '.')) return true;
            }
            return false;
        }

        public InertiaProps Apply(object? value)
        {
            var owned = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var root = CopyObject(value, owned);
            foreach (var (path, start, item) in _assignments)
            {
                Assign(root, path, start, item, owned);
            }

            return root;
        }
    }

    /// <summary>
    /// A cached prop's store entry (<see cref="CacheEntry"/>), and the prop as the walk writes it. The JSON is HTML-safe, so the same bytes
    /// fit JSON responses and the page <c>&lt;script&gt;</c>.
    /// </summary>
    internal byte[] CreateCacheEntry(Type valueType, object? value, ScrollMetadata? scroll, PropCaching caching, ReadOnlySpan<char> path, out CachedProp prop)
    {
        if (value is InertiaProp)
        {
            throw new InvalidOperationException($"The cached prop at '{new string(path)}' resolved to an InertiaProp. Cache() needs a plain value.");
        }

        using var buffer = new PooledBufferWriter(256);
        var scrollLength = CacheEntry.BeginProp(buffer, scroll);
        using (var writer = new Utf8JsonWriter(buffer, _htmlWriterOptions))
        {
            if (PreserveBigIntegers)
            {
                // Use the preserving converters (also for BigInteger), then cache plain numbers so either response mode can reuse them.
                using var resolved = new PooledBufferWriter(256);
                using (var preservingWriter = new Utf8JsonWriter(resolved, _htmlWriterOptions)) WriteValue(preservingWriter);
                using var document = JsonDocument.Parse(resolved.WrittenMemory);
                BigIntegerConverters.WriteUnwrapped(writer, document.RootElement);
            }
            else WriteValue(writer);
        }

        var (freshUntil, expiresAt) = Caching.Times(caching.Duration, caching.Expiration);
        return CacheEntry.EndProp(buffer, scroll, scrollLength, freshUntil, expiresAt, caching.Tags, out prop);

        void WriteValue(Utf8JsonWriter writer)
        {
            if (value is null or JsonElement or JsonNode || valueType == typeof(object)) WritePlainValue(writer, value);
            else JsonSerializer.Serialize(writer, value, TypeEntry(valueType).Info);
        }
    }

    internal readonly record struct RescuedCachedProp(Exception Exception);

    // The claim lasts through storage, so a parallel loader publishes its value before another request can load the same key. A store
    // that does not finish at once is handed to the render's pending stores: the render awaits them together, and the claim ends with it.
    internal async ValueTask<object?> LoadCachedPropAsync(InertiaProp prop, IServiceProvider? services, PendingStores stores, CancellationToken cancellationToken)
    {
        var caching = prop.Caching!;
        var retry = false;
        // The first load shows which tables the value depends on. It is not stored, so there is nothing for others to wait for.
        if (prop.Tables is { } tables && !tables.Covers(caching))
            return (await LoadAndStoreAsync(prop, services, null, stores, checkStore: false, cancellationToken)).Value;
        if (!Caching.TryBeginFill(caching.StoreKey, caching.Tags, out var completion))
        {
            var shared = await Metrics.WaitAsync(completion.Task, "prop", cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (shared is not null && caching.Accepts(shared.Length) && CacheEntry.TryReadProp(shared, TimeProvider.GetUtcNow().ToUnixTimeMilliseconds(), out var filled)) return filled with { Source = PropSource.Joined };
            if (!Options.Props.ShareCacheRecovery)
            {
                if (await Caching.GetPropAsync(caching, cancellationToken, Metrics, Options.Mount) is { } stored) return stored;
                Metrics.Retry("prop");
                return (await LoadAndStoreAsync(prop, services, null, stores, checkStore: false, cancellationToken)).Value;
            }
            if (!Caching.TryRecover(caching.StoreKey, caching.Tags, ref completion))
            {
                shared = await Metrics.WaitAsync(completion.Task, "prop", cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (shared is not null && caching.Accepts(shared.Length) && CacheEntry.TryReadProp(shared, TimeProvider.GetUtcNow().ToUnixTimeMilliseconds(), out var recovered)) return recovered with { Source = PropSource.Joined };
                if (await Caching.GetPropAsync(caching, cancellationToken, Metrics, Options.Mount) is { } stored) return stored;
                if (prop.Tables is not null) // the shared loads read a new table, so neither was stored
                    return (await LoadAndStoreAsync(prop, services, null, stores, checkStore: false, cancellationToken)).Value;
                var failure = new InvalidOperationException("The shared prop fill and its replacement produced no value.");
                return prop.ShouldRescue ? new RescuedCachedProp(failure) : throw failure;
            }
            retry = true;
        }

        var handedOff = false;
        try
        {
            // A write of this app instance since the caller's lookup is read before loading, so one page never shows two values of a
            // key. Otherwise the loader runs at once and its store looks first (another instance may have written the key meanwhile).
            if (retry) await InertiaCaching.BackoffAsync(cancellationToken);
            var recheck = Caching.WrittenSince(caching.StoreKey, stores.WriteSequence);
            if (recheck && await Caching.GetPropAsync(caching, cancellationToken, Metrics, Options.Mount) is { } hit) return hit;
            if (retry) Metrics.Retry("prop");
            object? value;
            (value, handedOff) = await LoadAndStoreAsync(prop, services, completion, stores, checkStore: !recheck, cancellationToken);
            return value;
        }
        finally
        {
            if (!handedOff) Caching.EndFill(caching.StoreKey, completion);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The prop cached under '{Key}' tracks tables, but its loader read none that is tracked, so it is not cached. Call TrackCachedTables() on the DbContext options, or drop TrackTables().")]
    private static partial void LogNoTables(ILogger logger, string key);

    // Only a claimed fill hands its store off: a retry without a claim stores before it returns, so a later prop of the same page with
    // the same key reads its value.
    private async ValueTask<(object? Value, bool HandedOff)> LoadAndStoreAsync(InertiaProp prop, IServiceProvider? services,
        TaskCompletionSource<byte[]?>? completion, PendingStores stores, bool checkStore, CancellationToken cancellationToken)
    {
        var caching = prop.Caching!;
        cancellationToken.ThrowIfCancellationRequested();
        var stamp = Caching.InvalidationStamp(caching.StoreKey, caching.Tags);
        // Usually the fence read with this key's miss: no round trip of its own, and still taken before the loader starts.
        var observed = await Caching.ObserveMissAsync(caching.StoreKey, cancellationToken);
        object? value;
        try
        {
            value = await prop.ResolveAsync(services, cancellationToken);
        }
        catch (Exception ex) when (prop.ShouldRescue && !(ex is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            return (new RescuedCachedProp(ex), false);
        }

        var entry = CreateCacheEntry(prop.ValueType, value, PropsWriter.ScrollOf(prop, value), caching, caching.Key, out var stored);
        if (prop.Tables is { } tables && !tables.Covers(caching))
        {
            if (!tables.Any && Interlocked.Exchange(ref tables.Warned, 1) == 0) LogNoTables(Logger, caching.Key);
            return (stored, false);
        }

        if (!caching.Accepts(entry.Length))
        {
            Metrics.Store(InertiaCacheEntryKind.Prop, "policy", "attempt");
            Metrics.Store(InertiaCacheEntryKind.Prop, "policy", "rejected", entry.Length);
            return (stored, false);
        }
        if (completion is null)
        {
            await Caching.SetAsync(caching.StoreKey, entry, caching.Expiration, caching.Tags, cancellationToken, stamp,
                ifAbsent: observed is not null, observed: observed);
            return (stored, false);
        }

        var storeToken = stores.Token(cancellationToken);
        var storing = observed is null && checkStore
            ? StoreIfAbsentAsync(caching, entry, stamp, storeToken)
            : Caching.SetAsync(caching.StoreKey, entry, caching.Expiration, caching.Tags, storeToken, stamp,
                ifAbsent: observed is not null, observed: observed);
        if (!storing.IsCompleted)
        {
            stores.Add(PublishAsync(storing, completion, entry, caching.StoreKey), entry.Length);
            return (stored, true);
        }

        if (storing.Result) completion.SetResult(entry); // a value loaded before a removal or replacement is this request's only
        return (stored, false);
    }

    // A value found is kept (the fill's waiters read it from the store); this request still returns the value it loaded.
    private async ValueTask<bool> StoreIfAbsentAsync(PropCaching caching, byte[] entry, long stamp, CancellationToken cancellationToken)
    {
        if (Caching.Store is IInertiaAddStore)
            return await Caching.SetAsync(caching.StoreKey, entry, caching.Expiration, caching.Tags, cancellationToken, stamp, ifAbsent: true);
        if (await Caching.GetPropAsync(caching, cancellationToken, Metrics, Options.Mount) is not null)
        {
            // A different instance won. Any still-planned miss predating this observation needs the same
            // post-claim recheck as a miss predating a write by this instance.
            Caching.MarkWritten(caching.StoreKey);
            return false;
        }
        return await Caching.SetAsync(caching.StoreKey, entry, caching.Expiration, caching.Tags, cancellationToken, stamp);
    }

    // Never throws: a store failure is logged by SetAsync, and a cancelled store (the request is gone) is the result.
    private async Task<bool> PublishAsync(ValueTask<bool> storing, TaskCompletionSource<byte[]?>? completion, byte[] entry, InertiaCacheKey key)
    {
        try
        {
            if (await storing) completion?.SetResult(entry);
            return false;
        }
        catch (OperationCanceledException)
        {
            return true;
        }
        finally
        {
            if (completion is not null) Caching.EndFill(key, completion);
        }
    }

    internal void WritePlainValue(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case JsonElement element:
                WriteElement(writer, element);
                break;
            case JsonNode node:
                WriteNode(writer, node);
                break;
            default:
                JsonSerializer.Serialize(writer, value, TypeEntry(value.GetType()).Info);
                break;
        }
    }

    internal void WriteElement(Utf8JsonWriter writer, JsonElement element)
    {
        if (PreserveBigIntegers) BigIntegerConverters.WriteElement(writer, element);
        else if (Options.PreserveBigIntegers) BigIntegerConverters.WriteUnwrapped(writer, element);
        else element.WriteTo(writer);
    }

    internal void WriteNode(Utf8JsonWriter writer, JsonNode node)
    {
        if (PreserveBigIntegers) BigIntegerConverters.WriteNode(writer, node, SerializerOptions);
        else node.WriteTo(writer, SerializerOptions);
    }

    internal (JsonTypeInfo Info, object? Discriminator, string? DiscriminatorName) ObjectContract(object value, JsonTypeInfo info)
    {
        var runtime = value.GetType();
        if (runtime == info.Type || info.PolymorphismOptions is not { } polymorphism) return (info, null, null);
        JsonDerivedType? selected = null;
        foreach (var derived in polymorphism.DerivedTypes)
        {
            if (derived.DerivedType == runtime)
                return (SerializerOptions.GetTypeInfo(runtime), derived.TypeDiscriminator, polymorphism.TypeDiscriminatorPropertyName);
        }
        switch (polymorphism.UnknownDerivedTypeHandling)
        {
            case JsonUnknownDerivedTypeHandling.FailSerialization:
                throw new NotSupportedException($"Runtime type '{runtime}' is not registered for polymorphic type '{info.Type}'.");
            case JsonUnknownDerivedTypeHandling.FallBackToNearestAncestor:
                foreach (var candidate in polymorphism.DerivedTypes)
                {
                    if (!candidate.DerivedType.IsAssignableFrom(runtime)) continue;
                    if (polymorphism.DerivedTypes.Any(other => other.DerivedType != candidate.DerivedType
                        && candidate.DerivedType.IsAssignableFrom(other.DerivedType) && other.DerivedType.IsAssignableFrom(runtime))) continue;
                    if (selected is not null) throw new NotSupportedException($"Runtime type '{runtime}' has ambiguous registered polymorphic ancestors.");
                    selected = candidate;
                }
                break;
        }
        return selected is { } ancestor
            ? (SerializerOptions.GetTypeInfo(ancestor.DerivedType), ancestor.TypeDiscriminator, polymorphism.TypeDiscriminatorPropertyName)
            : (info, null, null);
    }

    /// <summary>
    /// The JSON property names of a typed dictionary's keys, in enumeration order, as System.Text.Json writes them: string keys
    /// through <see cref="JsonSerializerOptions.DictionaryKeyPolicy"/>, other keys through their dictionary key converter.
    /// </summary>
    internal string[] DictionaryKeys(IDictionary dictionary, JsonTypeInfo info)
    {
        var keys = new string[dictionary.Count];
        var i = 0;
        var keyType = info.KeyType;
        var builtIn = keyType is not null
            && SerializerOptions.GetTypeInfo(keyType).Converter.GetType().Assembly == typeof(JsonSerializer).Assembly;
        if (builtIn && keyType == typeof(string))
        {
            var policy = SerializerOptions.DictionaryKeyPolicy;
            foreach (DictionaryEntry entry in dictionary)
            {
                var key = (string)entry.Key;
                keys[i++] = policy?.ConvertName(key) ?? key;
            }

            return keys;
        }

        if (builtIn && (keyType == typeof(int) || keyType == typeof(long) || keyType == typeof(Guid)))
        {
            foreach (DictionaryEntry entry in dictionary)
            {
                keys[i++] = entry.Key switch
                {
                    int number => number.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    long number => number.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Guid guid => guid.ToString("D"),
                    _ => throw new InvalidOperationException("The dictionary key does not match its JSON contract."),
                };
            }

            return keys;
        }

        // The default object converter dispatches property names through the runtime key converter, preserving enum naming
        // and custom converters without constructing a probe dictionary. This also supports read-only dictionaries.
#pragma warning disable CA2263 // GetTypeInfo<T>() exists only on .NET 11; net10.0 compiles this line too.
        var converter = (JsonConverter<object>)(keyType == typeof(object)
            ? SerializerOptions.GetTypeInfo(typeof(object)) : InertiaJsonContext.Default.GetTypeInfo(typeof(object))!).Converter;
#pragma warning restore CA2263
        IDictionary? probe = null;
        using var buffer = new PooledBufferWriter(256);
        using var writer = new Utf8JsonWriter(buffer);
        foreach (DictionaryEntry entry in dictionary)
        {
            buffer.Reset();
            writer.Reset(buffer);
            if (entry.Key.GetType() == keyType || keyType == typeof(object))
            {
                writer.WriteStartObject();
                converter.WriteAsPropertyName(writer, entry.Key, SerializerOptions);
                writer.WriteNullValue();
                writer.WriteEndObject();
            }
            else
            {
                // A converter on a declared base key type must see that type, rather than the derived runtime key type.
                probe ??= info.CreateObject?.Invoke() as IDictionary
                    ?? throw new NotSupportedException("A dictionary without a mutable factory cannot traverse derived key types. Materialize a mutable dictionary before using nested props.");
                var defaultValue = info.ElementType is { IsValueType: true } valueType && Nullable.GetUnderlyingType(valueType) is null
                    ? _defaultValues.GetOrAdd(valueType, CreateDefaultValue) : null;
                probe.Clear();
                probe.Add(entry.Key, defaultValue);
                JsonSerializer.Serialize(writer, probe, info);
            }

            writer.Flush();
            var reader = new Utf8JsonReader(buffer.WrittenMemory.Span);
            reader.Read();
            reader.Read();
            keys[i++] = reader.GetString() ?? "";
        }

        return keys;
    }

    private bool ComputeContainsProps(Type type, HashSet<Type> visiting)
    {
        // object: the slot may hold a prop at runtime (object[], List<object>, an object property), so it is walked and
        // each value is then handled by its runtime type.
        if (type == typeof(object)
            || typeof(InertiaProp).IsAssignableFrom(type)
            || typeof(IReadOnlyDictionary<string, object?>).IsAssignableFrom(type)
            || typeof(IDictionary<string, object?>).IsAssignableFrom(type))
        {
            return true;
        }

        if (type == typeof(string) || type.IsPrimitive || !visiting.Add(type))
        {
            return false;
        }

        JsonTypeInfo info;
        try
        {
            info = SerializerOptions.GetTypeInfo(type);
        }
        catch (NotSupportedException)
        {
            return false;
        }

        return info.Kind switch
        {
            JsonTypeInfoKind.Object => info.Properties.Any(p => ComputeContainsProps(p.PropertyType, visiting))
                || (info.PolymorphismOptions?.DerivedTypes.Any(d => ComputeContainsProps(d.DerivedType, visiting)) ?? false),
            JsonTypeInfoKind.Enumerable or JsonTypeInfoKind.Dictionary => info.ElementType is { } elementType && ComputeContainsProps(elementType, visiting),
            _ => false,
        };
    }

    // JSON safe to embed in <script>: '<', '>', '&', '/', quotes, '+', '`' and U+2028/2029 are \u-escaped, so "</script>" and "<!--" cannot appear.
    private static JavaScriptEncoder CreateHtmlSafeEncoder()
    {
        var settings = new TextEncoderSettings(UnicodeRanges.All);
        settings.ForbidCharacters('<', '>', '&', '/', '\'', '"', '+', '`', (char)0x2028, (char)0x2029);
        return JavaScriptEncoder.Create(settings);
    }
}
