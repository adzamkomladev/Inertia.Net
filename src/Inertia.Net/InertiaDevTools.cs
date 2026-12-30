using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Inertia.Net;

/// <summary>Settings for the Inertia DevTools recorder (<see cref="InertiaDevToolsExtensions.AddInertiaDevTools"/>).</summary>
public sealed class InertiaDevToolsOptions
{
    /// <summary>Whether requests are recorded. Null (the default) records in Development only.</summary>
    public bool? Enabled { get; set; }

    /// <summary>Omit HTTP headers and bodies, actual URLs, redirect targets, source paths and prop values.
    /// Route patterns, component names, timing, work summaries and DevTools correlation IDs remain visible.</summary>
    public bool MetadataOnly { get; set; }

    /// <summary>Paths not to record, matched exactly or by a trailing <c>*</c> prefix wildcard.</summary>
    public IList<string> ExcludePaths { get; } = new List<string>();

    /// <summary>
    /// Who may read the recorded entries. Null (the default) allows requests from this machine (a loopback connection to a loopback host
    /// name) in Development and nobody elsewhere. When set, the read API answers only requests this returns true for (for example a
    /// signed-in developer, or a container's host network), and <c>404</c> otherwise.
    /// </summary>
    public Func<HttpContext, bool>? Authorize { get; set; }

    /// <summary>Entries kept per browser tab; older ones are dropped. Default 100.</summary>
    public int MaxEntriesPerTab { get; set; } = 100;

    /// <summary>Entries kept in all. Default 1000.</summary>
    public int MaxEntries { get; set; } = 1000;

    /// <summary>How long an entry is kept. Default 30 minutes.</summary>
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Request bodies larger than this are not recorded (reason <c>too-large</c>). Default 64 KiB. Unknown-length streams are not
    /// buffered for recording; already seekable bodies can still be captured up to this limit.
    /// </summary>
    public int MaxBodyBytes { get; set; } = 64 * 1024;

    /// <summary>
    /// Pages or ordinary response bodies larger than this are not copied for recording: page entries keep the component, request type, status and size
    /// (<c>__meta.responseBytes</c>), and its response body is omitted (reason <c>too-large</c>). The browser still receives the whole
    /// page. Default 1 MiB.
    /// </summary>
    public int MaxResponseBytes { get; set; } = 1024 * 1024;

    /// <summary>Maximum paths in each prop metadata, work and size map, from zero to 512. Defaults to 512.
    /// Use MaxResponseBytes separately to limit captured values.</summary>
    public int MaxPropPaths { get; set; } = DevToolsCapture.MaxPaths;

    /// <summary>Warn in Development when full page JSON exceeds this many UTF-8 bytes. Null disables the warning.</summary>
    public int? FullPageBudgetBytes { get; set; }

    /// <summary>Warn in Development when partial page JSON exceeds this many UTF-8 bytes. Null disables the warning.</summary>
    public int? PartialPageBudgetBytes { get; set; }

    /// <summary>
    /// The serialized size of all kept entries; the oldest are dropped past it, and an entry larger than it is not kept. Applies together
    /// with <see cref="MaxEntriesPerTab"/>, <see cref="MaxEntries"/> and <see cref="MaxAge"/>. Default 64 MiB.
    /// </summary>
    public long MaxTotalBytes { get; set; } = 64L * 1024 * 1024;

    /// <summary>
    /// Prop, body, URL query and header names whose values are replaced with <c>[REDACTED]</c>, compared without case. Names containing
    /// <c>password</c>, <c>secret</c>, <c>token</c>, <c>authorization</c>, <c>cookie</c> or <c>api_key</c>/<c>apikey</c> are always redacted.
    /// </summary>
    public ISet<string> RedactedKeys { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Support for the Inertia DevTools browser extension (the DevTools protocol of Inertia v3): every request through
/// <c>app.UseInertia()</c> is recorded in memory and read back by the extension. Sensitive values are redacted; nothing leaves the app.
/// </summary>
public static class InertiaDevToolsExtensions
{
    /// <summary>The path prefix of the read API.</summary>
    public const string PathPrefix = "/_inertia/devtools";

    /// <summary>
    /// Adds the DevTools recorder. It records only while <see cref="InertiaDevToolsOptions.Enabled"/> (Development by default); map the
    /// read API with <see cref="MapInertiaDevTools"/>. Call it before <c>app.UseInertia()</c> is built, i.e. at service registration.
    /// </summary>
    public static IServiceCollection AddInertiaDevTools(this IServiceCollection services, Action<InertiaDevToolsOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var options = services.AddOptions<InertiaDevToolsOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        options.Validate(o => o.MaxEntriesPerTab > 0 && o.MaxEntries > 0 && o.MaxAge > TimeSpan.Zero && o.MaxBodyBytes >= 0
            && o.MaxPropPaths is >= 0 and <= DevToolsCapture.MaxPaths && o.MaxResponseBytes >= 0 && o.MaxTotalBytes > 0 && o.FullPageBudgetBytes is not < 0 && o.PartialPageBudgetBytes is not < 0,
            "InertiaDevToolsOptions limits must be positive.").ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<DevToolsRecorder>();
        return services;
    }

    /// <summary>
    /// Maps the DevTools read API: <c>GET /_inertia/devtools/entries/{id}</c> and <c>GET /_inertia/devtools/entries</c> (newest first; optional
    /// <c>component</c>, <c>type</c>, <c>exclude</c>, <c>offset</c> and <c>limit</c> query parameters). Both answer <c>404</c> when recording is
    /// off or <see cref="InertiaDevToolsOptions.Authorize"/> refuses the request.
    /// </summary>
    public static IEndpointConventionBuilder MapInertiaDevTools(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var recorder = endpoints.ServiceProvider.GetService<DevToolsRecorder>()
            ?? throw new InvalidOperationException("Inertia DevTools services are not registered. Call services.AddInertiaDevTools() at startup.");
        var group = endpoints.MapGroup(PathPrefix);
        group.MapGet("/entries/{id}", recorder.GetEntryAsync);
        group.MapGet("/entries", recorder.ListEntriesAsync);
        return group;
    }
}

/// <summary>Per-request recording state, on <see cref="HttpContext.Features"/> while a request is recorded.</summary>
internal sealed partial class DevToolsCapture(string id, long started, int maxPageBytes = int.MaxValue)
{
    internal Dictionary<string, Dictionary<string, JsonNode?>> PropMetadata { get; } = new(StringComparer.Ordinal);
    internal bool DeferredRequest { get; init; }

    internal void RecordProp(ReadOnlySpan<char> name, InertiaProp? prop, InertiaRequest request)
    {
        if (Track(name, prop) is not { } work) return;
        var path = work.Path;
        var type = prop?.IsAlways == true ? "always" : prop?.ScrollWrapper is not null ? "scroll"
            : prop?.Load == PropLoad.Deferred ? DeferredRequest ? "defer" : null
            : prop?.Load == PropLoad.Optional ? "optional"
            : prop?.IsMerge == true ? "merge" : prop?.IsOnce == true ? "once" : null;
        var reset = request.Reset?.Contains(path, StringComparer.Ordinal) == true;
        if (prop is null && !reset)
        {
            PropMetadata[path] = PlainMetadata; // a nested value: thousands per large page, all the same
            return;
        }

        var prepend = prop is { IsMerge: true, AppendAtRoot: false, AppendPaths: null }
            || prop is { IsMerge: true, PrependPaths.Count: > 0 } && prop.AppendPaths is null;
        if (prop?.ScrollWrapper is not null)
            prepend = request.MergeIntentPrepend && prop.AppendPaths is not { Count: > 0 };
        var meta = new Dictionary<string, JsonNode?>
        {
            ["inertiaType"] = type is null ? null : JsonValue.Create(type),
            ["deferGroup"] = prop?.Load == PropLoad.Deferred && DeferredRequest ? JsonValue.Create(prop.Group) : null,
            ["once"] = prop?.IsOnce == true,
            ["live"] = prop?.LiveSpec is not null,
            ["reset"] = reset,
            ["mergeDirection"] = prop?.IsMerge == true ? JsonValue.Create(prepend ? "prepend" : "append") : null,
            ["deepMerge"] = prop?.IsMerge == true && (prop.IsDeepMerge || prop.MatchOnKeys is { Count: > 0 }),
        };
        PropMetadata[path] = meta;
    }

    // Shared by every plain path: read only (RecordDuration copies it before adding to it). Its nodes are never given a parent.
    private static readonly Dictionary<string, JsonNode?> PlainMetadata = new()
    {
        ["inertiaType"] = null,
        ["deferGroup"] = null,
        ["once"] = false,
        ["live"] = false,
        ["reset"] = false,
        ["mergeDirection"] = null,
        ["deepMerge"] = false,
    };

    /// <summary>How long the prop's loader (or its cache lookup) took, as <c>durationMs</c> in the entry's prop metadata.</summary>
    internal void RecordDuration(ReadOnlySpan<char> name, TimeSpan elapsed)
    {
        if (Find(name) is not { } work) return;
        work.Duration += elapsed.TotalMilliseconds;
        var path = work.Path;
        if (!PropMetadata.TryGetValue(path, out var meta)) PropMetadata[path] = meta = [];
        else if (ReferenceEquals(meta, PlainMetadata)) PropMetadata[path] = meta = new(meta);
        meta["durationMs"] = Math.Round(elapsed.TotalMilliseconds, 2);
    }

    private ArrayBufferWriter<byte>? _response;
    internal bool ResponseStreamed { get; set; }
    internal bool ResponseTooLarge { get; private set; }
    internal ReadOnlyMemory<byte> ResponseBytes => _response?.WrittenMemory ?? ReadOnlyMemory<byte>.Empty;
    internal (string File, int Line)? RenderSource { get; set; }

    internal void RecordResponse(ReadOnlySpan<byte> bytes)
    {
        if (PageBytes > 0 || ResponseStreamed || ResponseTooLarge) return;
        if (bytes.Length > MaxPageBytes - (_response?.WrittenCount ?? 0))
        {
            ResponseTooLarge = true;
            _response = null;
            return;
        }
        (_response ??= new ArrayBufferWriter<byte>()).Write(bytes);
    }

    /// <summary>Pages up to this size are copied into <see cref="PageJson"/> (<see cref="InertiaDevToolsOptions.MaxResponseBytes"/>).</summary>
    public int MaxPageBytes { get; } = maxPageBytes;

    /// <summary>The rendered page's size in bytes, or 0 when no page was rendered.</summary>
    public int PageBytes { get; set; }

    public string Id { get; } = id;

    public long Started { get; } = started;

    public string? Component { get; set; }

    public byte[]? PageJson { get; set; }
}

/// <summary>Records entries and serves them (docs: inertiajs.com/docs/v3/advanced/devtools-protocol).</summary>
internal sealed partial class DevToolsRecorder
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly string[] SensitiveFragments = ["password", "secret", "token", "authorization", "cookie", "apikey", "api_key", "api-key"];
    private const string Redacted = "[REDACTED]";

    private readonly InertiaDevToolsOptions _options;
    private readonly bool _enabled;
    private readonly bool _development;
    private readonly TimeProvider _time;
    private readonly PageComponentCheck _pages;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Stored> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LinkedList<Stored>> _byTab = new(StringComparer.Ordinal);
    private long _bytes; // full entry lengths in _byId; summaries share the same bytes
    private long _sequence;

    public DevToolsRecorder(IOptions<InertiaDevToolsOptions> options, IHostEnvironment environment, TimeProvider time, PageComponentCheck pages, ILogger<DevToolsRecorder> logger)
    {
        _options = options.Value;
        _development = environment.IsDevelopment();
        _enabled = _options.Enabled ?? _development;
        if (_enabled) Recording = true;
        _time = time;
        _pages = pages;
        _logger = logger;
        if (_enabled && !_development && _options.Authorize is null)
        {
            LogNoReader(logger);
        }
    }

    // Set once any app records: until then a render skips the capture lookup (the same idea as InertiaProp.ParallelUsed).
    internal static volatile bool Recording;

    public bool Enabled => _enabled;

    internal long RetainedBytes
    {
        get
        {
            lock (_lock)
            {
                return _bytes;
            }
        }
    }

    internal int Count
    {
        get
        {
            lock (_lock)
            {
                return _byId.Count;
            }
        }
    }

    /// <summary>Starts recording the request, or returns null for the read API itself and while recording is off.</summary>
    public DevToolsCapture? Begin(HttpContext httpContext)
    {
        var request = httpContext.Request;
        if (!_enabled || httpContext.Features.Get<InertiaFeature>()?.Sensitive == true
            || httpContext.GetEndpoint()?.Metadata.GetMetadata<InertiaSensitiveAttribute>() is not null
            || request.Path.StartsWithSegments(InertiaDevToolsExtensions.PathPrefix, StringComparison.OrdinalIgnoreCase)
            || SsrGateway.IsExcluded(_options.ExcludePaths, request.Path.Value))
        {
            return null;
        }

        var capture = new DevToolsCapture(Guid.CreateVersion7().ToString("N"), Stopwatch.GetTimestamp(), _options.MetadataOnly ? 0 : _options.MaxResponseBytes)
        {
            PathLimit = _options.MetadataOnly ? 0 : _options.MaxPropPaths,
            Recorder = this,
            DeferredRequest = !StringValues.IsNullOrEmpty(request.Headers["X-Inertia-Devtools-Deferred"]),
        };
        httpContext.Features.Set(capture);
        if (!_options.MetadataOnly && !string.IsNullOrEmpty(request.Headers[InertiaHeaders.Inertia]) && IsTextBody(request)
            && request.ContentLength is > 0 && request.ContentLength <= _options.MaxBodyBytes)
        {
            request.EnableBuffering(); // read back after the handler
        }

        httpContext.Response.OnStarting(static state =>
        {
            var (http, capture) = ((HttpContext, DevToolsCapture))state;
            var headers = http.Response.Headers;
            headers["X-Inertia-Devtools-Id"] = capture.Id;
            if (http.Request.PathBase.HasValue)
                headers["X-Inertia-Devtools-Base-Path"] = http.Request.PathBase.ToUriComponent();
            // A prefetch must not move the batch cursor, so it answers with its own id.
            var parent = http.Request.Headers["X-Inertia-Devtools-Parent"].ToString();
            headers["X-Inertia-Devtools-Parent-Out"] = parent.Length == 0 || IsPrefetch(http.Request) ? capture.Id : parent;
            return Task.CompletedTask;
        }, (httpContext, capture));
        return capture;
    }

    /// <summary>Stores the entry. Never throws: a recording failure is logged and the request is unaffected.</summary>
    public async Task CompleteAsync(HttpContext httpContext, DevToolsCapture capture, bool failed)
    {
        try
        {
            if (_development && (capture.Partial ? _options.PartialPageBudgetBytes : _options.FullPageBudgetBytes) is { } budget
                && capture.PageBytes > budget)
                LogBudget(_logger, capture.Partial ? "partial" : "full", capture.PageBytes, budget);
            if (httpContext.Features.Get<InertiaFeature>()?.Sensitive == true) return;
            var requestBody = _options.MetadataOnly ? Body.Omitted("metadata-only") : await ReadRequestBodyAsync(httpContext.Request);
            var bypass = httpContext.Features.Get<InertiaFeature>()?.OutputCacheBypass;
            if (bypass is "ssr-fallback" or "render-behind") capture.RenderOutcome = bypass;
            var now = _time.GetUtcNow();
            var tab = RecordedHeader(httpContext.Request.Headers, "X-Inertia-Devtools-Tab");
            var requestType = RequestType(httpContext.Request, capture.PageBytes > 0);
            var (json, summary) = Write(httpContext, capture, requestBody, requestType, tab, now, failed);
            Add(new Stored(capture.Id, tab ?? "", capture.Component, requestType, now, json, summary, Interlocked.Increment(ref _sequence)));
        }
        catch (Exception ex)
        {
            LogRecordingFailed(_logger, ex, httpContext.Request.Path);
        }
    }

    /// <summary>The discovery tag for the first HTML response: the entry id as a JSON string.</summary>
    public static byte[] DiscoveryTag(string id, string? basePath = null) =>
        Encoding.UTF8.GetBytes($"<script data-inertia-devtools-id{(string.IsNullOrEmpty(basePath) ? "" : $" data-inertia-devtools-base-path=\"{System.Text.Encodings.Web.HtmlEncoder.Default.Encode(basePath)}\"")} type=\"application/json\">\"{id}\"</script>");

    internal Task GetEntryAsync(HttpContext httpContext)
    {
        if (!CanRead(httpContext))
        {
            return NotFound(httpContext);
        }

        var id = httpContext.Request.RouteValues["id"] as string ?? "";
        byte[]? json;
        lock (_lock)
        {
            Prune();
            json = _byId.TryGetValue(id, out var stored) ? stored.Json : null;
        }

        return json is null ? NotFound(httpContext) : WriteJsonAsync(httpContext, json);
    }

    internal Task ListEntriesAsync(HttpContext httpContext)
    {
        if (!CanRead(httpContext))
        {
            return NotFound(httpContext);
        }

        var query = httpContext.Request.Query;
        var component = query["component"].ToString();
        var types = Split(query["type"]);
        var excluded = Split(query["exclude"]);
        var offset = int.TryParse(query["offset"], NumberStyles.None, CultureInfo.InvariantCulture, out var o) ? o : 0;
        var limit = int.TryParse(query["limit"], NumberStyles.None, CultureInfo.InvariantCulture, out var l) ? l : int.MaxValue;
        List<ReadOnlyMemory<byte>> selected;
        lock (_lock)
        {
            Prune();
            selected = [.. _byId.Values
                .Where(e => (component.Length == 0 || e.Component == component)
                    && (types.Length == 0 || types.Contains(e.RequestType))
                    && !excluded.Contains(e.RequestType))
                .OrderByDescending(e => e.At)
                .ThenByDescending(e => e.Sequence)
                .Skip(offset)
                .Take(limit)
                .Select(e => e.Summary)];
        }

        return WriteListAsync(httpContext, selected);

        static string[] Split(StringValues value) => value.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private bool CanRead(HttpContext httpContext) =>
        _enabled && (_options.Authorize is { } authorize ? authorize(httpContext) : _development && IsLocal(httpContext));

    // The default reader: this machine only. The entries hold every user's props and bodies, so an app mistakenly run as Development on a
    // server must not serve them, and the Host check keeps a DNS-rebinding page from reading them through the developer's browser.
    // A reverse proxy on the same machine also connects from loopback, often with a loopback Host (nginx's default proxy_pass), so a
    // request carrying a forwarding header came from somewhere else. A proxy that adds none of them is not caught; Authorize is the boundary.
    private static bool IsLocal(HttpContext httpContext)
    {
        var remote = httpContext.Connection.RemoteIpAddress;
        // No address (a Unix socket or named pipe, often behind a proxy) is not proof of this machine.
        if (remote is null || !IPAddress.IsLoopback(remote)) return false;
        var headers = httpContext.Request.Headers;
        // A page on another site fetching the entries through the developer's browser.
        if (string.Equals(headers["Sec-Fetch-Site"], "cross-site", StringComparison.OrdinalIgnoreCase)) return false;
        if (headers.ContainsKey("X-Forwarded-For") || headers.ContainsKey("Forwarded") || headers.ContainsKey("X-Forwarded-Host")
            || headers.ContainsKey("X-Real-IP") || headers.ContainsKey("Via")) return false;
        var host = httpContext.Request.Host.Host;
        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));
    }

    private static Task NotFound(HttpContext httpContext)
    {
        httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
        return Task.CompletedTask;
    }

    // Writes the stored entries one by one: no second copy of them all is buffered for the response.
    private static async Task WriteListAsync(HttpContext httpContext, List<ReadOnlyMemory<byte>> entries)
    {
        httpContext.Response.ContentType = "application/json; charset=utf-8";
        httpContext.Response.Headers.CacheControl = "no-store";
        var body = httpContext.Response.BodyWriter;
        var buffered = 0;
        body.Write("["u8);
        for (var i = 0; i < entries.Count; i++)
        {
            if (i > 0) body.Write(","u8);
            buffered += entries[i].Length + 1;
            if (buffered < 16 * 1024) body.Write(entries[i].Span);
            else
            {
                if ((await body.WriteAsync(entries[i], httpContext.RequestAborted)).IsCompleted) return;
                buffered = 0;
            }
        }

        body.Write("]"u8);
        await body.FlushAsync(httpContext.RequestAborted);
    }

    private static async Task WriteJsonAsync(HttpContext httpContext, ReadOnlyMemory<byte> json)
    {
        httpContext.Response.ContentType = "application/json; charset=utf-8";
        httpContext.Response.Headers.CacheControl = "no-store";
        await httpContext.Response.Body.WriteAsync(json, httpContext.RequestAborted);
    }

    private void Add(Stored entry)
    {
        if (entry.Size > _options.MaxTotalBytes)
        {
            return; // larger than the whole budget: never kept
        }

        lock (_lock)
        {
            Prune();
            if (!_byTab.TryGetValue(entry.Tab, out var list))
            {
                _byTab[entry.Tab] = list = new LinkedList<Stored>();
            }

            list.AddLast(entry);
            _byId[entry.Id] = entry;
            _bytes += entry.Size;
            if (entry.Tab.Length > 0 && list.Count > _options.MaxEntriesPerTab)
            {
                Remove(list.First!.Value);
            }

            // The oldest entry of all, which is the first of some tab.
            while (_byId.Count > _options.MaxEntries || _bytes > _options.MaxTotalBytes)
            {
                Remove(_byTab.Values.Select(l => l.First!.Value).MinBy(e => (e.At, e.Sequence))!);
            }
        }
    }

    // Drops expired entries from the front of each tab (entries are added in time order).
    private void Prune()
    {
        var cutoff = _time.GetUtcNow() - _options.MaxAge;
        foreach (var list in _byTab.Values.ToList())
        {
            while (list.First is { } first && first.Value.At <= cutoff)
            {
                Remove(first.Value);
            }
        }
    }

    private void Remove(Stored entry)
    {
        if (_byId.Remove(entry.Id))
        {
            _bytes -= entry.Size;
        }

        if (_byTab.TryGetValue(entry.Tab, out var list))
        {
            list.Remove(entry);
            if (list.Count == 0)
            {
                _byTab.Remove(entry.Tab);
            }
        }
    }

    // The protocol's request type table, first match wins.
    internal static string RequestType(HttpRequest request, bool pageRendered)
    {
        var headers = request.Headers;
        if (!StringValues.IsNullOrEmpty(headers[InertiaPrecognition.Header]))
        {
            return "precognition";
        }

        if (string.IsNullOrEmpty(headers[InertiaHeaders.Inertia]))
        {
            return pageRendered ? "initial" : "http";
        }

        return !StringValues.IsNullOrEmpty(headers["X-Inertia-Devtools-Deferred"]) ? "deferred"
            : !StringValues.IsNullOrEmpty(headers["X-Inertia-Devtools-Poll"]) ? "poll"
            : !StringValues.IsNullOrEmpty(headers[InertiaHeaders.PartialComponent]) ? "partial"
            : IsPrefetch(request) ? "prefetch"
            : "navigate";
    }

    private static bool IsPrefetch(HttpRequest request) =>
        string.Equals(request.Headers[InertiaHeaders.Purpose], "prefetch", StringComparison.OrdinalIgnoreCase);

    // Metadata and list summaries must honor the same header masks as the detailed HTTP view.
    private string? RecordedHeader(IHeaderDictionary headers, string name)
    {
        var values = headers[name];
        if (StringValues.IsNullOrEmpty(values)) return null;
        return IsSensitive(name) ? Redacted : values.ToString();
    }

    private static bool IsTextBody(HttpRequest request) =>
        request.ContentType is { } type
        && (type.Contains("json", StringComparison.OrdinalIgnoreCase) || type.StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase));

    internal bool IsSensitive(string name)
    {
        if (_options.RedactedKeys.Contains(name))
        {
            return true;
        }

        foreach (var fragment in SensitiveFragments)
        {
            if (name.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<Body> ReadRequestBodyAsync(HttpRequest request)
    {
        var multipart = request.HasFormContentType && request.ContentType!.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase);
        var isInertia = !string.IsNullOrEmpty(request.Headers[InertiaHeaders.Inertia]);
        var parsedForm = multipart && isInertia && request.ContentLength is null
            ? request.HttpContext.Features.Get<IFormFeature>()?.Form : null;
        if (request.ContentLength == 0 || (request.ContentLength is null && parsedForm is null && !request.Headers.ContainsKey("Transfer-Encoding")))
        {
            return Body.Empty;
        }

        if (!isInertia)
        {
            return Body.Omitted("non-inertia-request");
        }

        if (multipart)
        {
            if (request.ContentLength > _options.MaxBodyBytes) return Body.Omitted("too-large");
            parsedForm ??= request.HttpContext.Features.Get<IFormFeature>()?.Form;
            if (parsedForm is null)
            {
                // Never consume or buffer a file upload merely for inspection.
                return Body.Omitted("streamed");
            }
            if (!FitsFormSummaryBudget(parsedForm, _options.MaxBodyBytes)) return Body.Omitted("too-large");
            var summary = new JsonObject();
            foreach (var (key, values) in parsedForm) summary[key] = values.ToString();
            foreach (var files in parsedForm.Files.GroupBy(file => file.Name))
            {
                var values = files.Select(file => (JsonNode)new JsonObject
                {
                    ["name"] = file.FileName,
                    ["size"] = file.Length >= 0 ? JsonValue.Create(file.Length) : null,
                    ["mimeType"] = file.ContentType,
                }).ToArray();
                summary[files.Key] = values.Length == 1 ? values[0] : new JsonArray(values);
            }
            return Body.Json(summary);
        }

        if (!IsTextBody(request))
        {
            return Body.Omitted(request.HasFormContentType ? "binary" : "non-textual");
        }

        if (request.ContentLength > _options.MaxBodyBytes)
        {
            return Body.Omitted("too-large");
        }

        if (!request.Body.CanSeek)
        {
            return Body.Omitted("streamed");
        }

        var position = request.Body.Position;
        try
        {
            request.Body.Position = 0;
            // Probe one byte past the declared length so an understated length cannot produce a partial recording.
            var limit = (int)(request.ContentLength ?? _options.MaxBodyBytes);
            var buffer = new byte[checked(limit + 1)];
            var read = 0;
            while (read < buffer.Length && await request.Body.ReadAsync(buffer.AsMemory(read), request.HttpContext.RequestAborted) is var n and > 0)
            {
                read += n;
            }

            if (read > limit)
            {
                return Body.Omitted("too-large");
            }

            string text;
            try { text = StrictUtf8.GetString(buffer, 0, read); }
            catch (DecoderFallbackException) { return Body.Omitted("unserializable"); }
            if (request.ContentType!.Contains("json", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    return Body.Json(JsonNode.Parse(text));
                }
                catch (JsonException)
                {
                    return Body.Omitted("unserializable");
                }
            }

            // A form: decoded into an object so its fields can be redacted.
            var form = new JsonObject();
            foreach (var (key, value) in QueryHelpers.ParseQuery(text))
            {
                form[key] = value.ToString();
            }

            return Body.Json(form);
        }
        finally
        {
            request.Body.Position = position;
        }
    }

    // Count individual strings before joining repeated values or constructing any JSON nodes.
    private static bool FitsFormSummaryBudget(IFormCollection form, long remaining)
    {
        bool Charge(string? text)
        {
            // Charge at least one byte for each item, including empty values and metadata.
            remaining -= 1L + Encoding.UTF8.GetByteCount(text ?? "");
            return remaining >= 0;
        }

        foreach (var (key, values) in form)
        {
            if (!Charge(key)) return false;
            foreach (var value in values)
            {
                if (!Charge(value)) return false;
            }
        }

        foreach (var file in form.Files)
        {
            if (!Charge(file.Name) || !Charge(file.FileName) || !Charge(file.ContentType)) return false;
        }

        return true;
    }

    private (byte[] Json, Range Summary) Write(HttpContext httpContext, DevToolsCapture capture, Body requestBody, string requestType, string? tab,
        DateTimeOffset now, bool failed)
    {
        var request = httpContext.Request;
        var response = httpContext.Response;
        // The page's lists are read from a tree whose values are never visited; the page itself and its prop values are copied from the
        // bytes with sensitive values replaced.
        var page = capture.PageJson is { } pageJson ? JsonNode.Parse(pageJson) as JsonObject : null;
        var status = failed && !response.HasStarted ? StatusCodes.Status500InternalServerError : response.StatusCode;

        // Sized for the captured page (written twice: the body and the prop values; none when it was too large to keep) and about 160 bytes
        // of metadata per recorded path, so a large entry takes one buffer instead of growing through several.
        var size = 4096L + 2L * (capture.PageJson?.Length ?? 0);
        foreach (var path in capture.PropMetadata.Keys) size += path.Length + 160;
        using var buffer = new PooledBufferWriter((int)Math.Min(size, Array.MaxLength));
        int summaryStart, summaryEnd;
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();

            writer.WritePropertyName("__meta");
            summaryStart = checked((int)(writer.BytesCommitted + writer.BytesPending));
            writer.WriteStartObject();
            writer.WriteString("id", capture.Id);
            writer.WriteString("method", request.Method);
            writer.WriteString("url", _options.MetadataOnly ? (httpContext.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? ""
                : RedactUrl(Microsoft.AspNetCore.Http.Extensions.UriHelper.GetEncodedUrl(request)));
            writer.WriteNumber("status", status);
            writer.WriteString("requestType", requestType);
            WriteStringOrNull(writer, "component", capture.Component);
            writer.WriteString("timestamp", now.ToString("O", CultureInfo.InvariantCulture));
            writer.WriteNumber("utime", now.ToUnixTimeMilliseconds() / 1000.0);
            WriteStringOrNull(writer, "tabUuid", tab);
            WriteStringOrNull(writer, "batchId", string.IsNullOrEmpty(request.Headers[InertiaHeaders.Inertia]) ? null : RecordedHeader(request.Headers, "X-Inertia-Devtools-Parent"));
            if (capture.PageBytes > 0)
            {
                writer.WriteNumber("responseBytes", capture.PageBytes);
            }

            writer.WriteNumber("serverTimingMs", Math.Round(Stopwatch.GetElapsedTime(capture.Started).TotalMilliseconds, 2));
            var location = RecordedHeader(response.Headers, InertiaHeaders.Location)
                ?? RecordedHeader(response.Headers, InertiaHeaders.Redirect)
                ?? (status is >= 300 and < 400 ? RecordedHeader(response.Headers, "Location") : null);
            if (!_options.MetadataOnly && location is not null)
            {
                writer.WriteString("redirectLocation", RedactUrl(location));
            }

            if (RecordedHeader(request.Headers, "X-Inertia-Devtools-Visit") is { } visit)
            {
                writer.WriteString("visitId", visit);
            }

            writer.WriteEndObject();
            summaryEnd = checked((int)(writer.BytesCommitted + writer.BytesPending));

            writer.WriteStartObject("http");
            WriteHeaders(writer, "requestHeaders", request.Headers);
            WriteHeaders(writer, "responseHeaders", response.Headers);
            WriteBody(writer, "requestBody", requestBody);
            WriteBody(writer, "responseBody", _options.MetadataOnly ? Body.Omitted("metadata-only")
                : page is not null ? Body.Page(capture.PageJson!)
                : capture.PageBytes > capture.MaxPageBytes ? Body.Omitted("too-large")
                : ReadResponseBody(response, capture));
            writer.WriteEndObject();

            WriteProps(writer, page, capture);
            WritePropValueBytes(writer, capture.PageJson, capture.PathLimit);
            capture.WriteWork(writer);

            writer.WriteStartObject("route");
            var endpoint = httpContext.GetEndpoint();
            writer.WriteString("uri", (endpoint as RouteEndpoint)?.RoutePattern.RawText ?? "");
            WriteStringOrNull(writer, "name", endpoint?.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName
                ?? endpoint?.Metadata.GetMetadata<IRouteNameMetadata>()?.RouteName);
            WriteStringOrNull(writer, "action", endpoint?.DisplayName);
            writer.WriteEndObject();

            writer.WritePropertyName("renderSource");
            if (!_options.MetadataOnly && capture.RenderSource is { } source)
            {
                writer.WriteStartObject();
                writer.WriteString("file", source.File);
                writer.WriteNumber("line", source.Line);
                writer.WriteEndObject();
            }
            else writer.WriteNullValue();
            WriteStringOrNull(writer, "componentPath", !_options.MetadataOnly && capture.Component is { } component ? _pages.Find(component) : null);
            writer.WriteEndObject();
        }

        return (buffer.WrittenMemory.ToArray(), summaryStart..summaryEnd);
    }

    private static Body ReadResponseBody(HttpResponse response, DevToolsCapture capture)
    {
        if (capture.ResponseStreamed) return Body.Omitted("streamed");
        if (capture.ResponseTooLarge || response.ContentLength > capture.MaxPageBytes) return Body.Omitted("too-large");
        if (capture.ResponseBytes.IsEmpty) return Body.Empty;
        var type = response.ContentType ?? "";
        if (type.Contains("html", StringComparison.OrdinalIgnoreCase) || type.Contains("xml", StringComparison.OrdinalIgnoreCase))
            return Body.Omitted("unserializable");
        if (type.Length > 0 && !type.StartsWith("text/", StringComparison.OrdinalIgnoreCase)
            && !type.Contains("json", StringComparison.OrdinalIgnoreCase))
            return Body.Omitted("binary");
        string text;
        try { text = StrictUtf8.GetString(capture.ResponseBytes.Span); }
        catch (DecoderFallbackException) { return Body.Omitted("unserializable"); }
        // A handler can echo structured input as plain text. Only JSON can be redacted by field name.
        var content = text.AsSpan().TrimStart().TrimStart('\uFEFF').TrimStart();
        if (content.StartsWith("<")) return Body.Omitted("unserializable");
        if (type.Contains("json", StringComparison.OrdinalIgnoreCase) || content.StartsWith("{") || content.StartsWith("["))
        {
            try { return Body.Json(JsonNode.Parse(text)); }
            catch (JsonException) { return Body.Omitted("unserializable"); }
        }
        return Body.Json(JsonValue.Create(text));
    }

    // Measure the exact serialized value, but omit a whole prop when any nested property would be redacted.
    private void WritePropValueBytes(Utf8JsonWriter writer, byte[]? page, int remaining)
    {
        if (page is null)
        {
            writer.WriteNull("propValueBytes");
            return;
        }

        writer.WriteStartObject("propValueBytes");
        var reader = new Utf8JsonReader(page);
        while (remaining > 0 && reader.Read())
        {
            if (reader.CurrentDepth != 1 || reader.TokenType != JsonTokenType.PropertyName || !reader.ValueTextEquals("props"u8)) continue;
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) break;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString()!;
                reader.Read();
                var start = reader.TokenStartIndex;
                var sensitive = IsSensitive(name);
                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                {
                    var depth = reader.CurrentDepth;
                    while (reader.Read() && reader.CurrentDepth > depth)
                    {
                        if (!sensitive && reader.TokenType == JsonTokenType.PropertyName)
                            sensitive = IsSensitive(reader.GetString()!);
                    }
                }

                if (!sensitive && name.Length <= DevToolsCapture.MaxPathLength)
                {
                    writer.WriteNumber(name, reader.BytesConsumed - start);
                    if (--remaining == 0) break;
                }
            }

            break;
        }

        writer.WriteEndObject();
    }

    // props: metadata per dotted path, from the page object's own lists; propValues: the top-level values, redacted.
    private void WriteProps(Utf8JsonWriter writer, JsonObject? page, DevToolsCapture capture)
    {
        var props = page?["props"] as JsonObject;
        var meta = new Dictionary<string, Dictionary<string, JsonNode?>>(StringComparer.Ordinal);
        Dictionary<string, JsonNode?>? ignored = null;
        Dictionary<string, JsonNode?> At(string path)
        {
            if (meta.TryGetValue(path, out var entry)) return entry;
            if (meta.Count >= capture.PathLimit || path.Length > DevToolsCapture.MaxPathLength)
            {
                capture.Truncate();
                return ignored ??= [];
            }
            return meta[path] = [];
        }
        string MergeOwner(string path) => capture.PropMetadata
            .Where(pair => pair.Value.GetValueOrDefault("mergeDirection") is not null
                && (path == pair.Key || path.StartsWith(pair.Key + ".", StringComparison.Ordinal)))
            .OrderByDescending(pair => pair.Key.Length)
            .Select(pair => pair.Key).FirstOrDefault() ?? path;

        foreach (var (key, _) in props ?? [])
        {
            At(key);
        }

        foreach (var shared in Strings(page?["sharedProps"]))
        {
            At(shared)["shared"] = true;
        }

        if (page?["deferredProps"] is JsonObject deferred)
        {
            foreach (var (group, paths) in deferred)
            {
                foreach (var path in Strings(paths))
                {
                    var entry = At(path);
                    entry["inertiaType"] = "defer";
                    entry["deferGroup"] = group;
                }
            }
        }

        foreach (var (list, direction) in new[] { ("mergeProps", "append"), ("prependProps", "prepend") })
        {
            foreach (var path in Strings(page?[list]))
            {
                var entry = At(MergeOwner(path));
                entry.TryAdd("inertiaType", "merge");
                entry["mergeDirection"] = direction;
            }
        }

        foreach (var path in Strings(page?["deepMergeProps"]))
        {
            var entry = At(path);
            entry.TryAdd("inertiaType", "merge");
            entry["deepMerge"] = true;
            entry["mergeDirection"] = "append";
        }

        if (page?["scrollProps"] is JsonObject scroll)
        {
            foreach (var (path, value) in scroll)
            {
                var entry = At(path);
                entry["inertiaType"] = "scroll";
                if (value?["reset"] is JsonValue reset && reset.TryGetValue<bool>(out var isReset) && isReset)
                {
                    entry["reset"] = true;
                }
            }
        }

        if (page?["onceProps"] is JsonObject once)
        {
            foreach (var (key, value) in once)
            {
                if (value?["prop"]?.GetValue<string>() is { } path)
                {
                    var entry = At(path);
                    entry.TryAdd("inertiaType", "once");
                    entry["once"] = true;
                }
            }
        }

        // A live prop keeps its own type (defer, once...) and lists its listeners and throttle.
        if (page?["liveProps"] is JsonObject live)
        {
            foreach (var (path, value) in live)
            {
                var entry = At(path);
                entry["live"] = true;
            }
        }

        foreach (var path in Strings(page?["rescuedProps"]))
        {
            At(path)["rescued"] = true;
        }

        // A recorded path the page's own lists did not name (most of them: every nested value) is written as recorded, after the others.
        foreach (var (path, recorded) in capture.PropMetadata)
        {
            if (meta.TryGetValue(path, out var entry))
                foreach (var (key, value) in recorded) entry[key] = value;
        }

        // Initial scheduled props have not been delivered yet; resolved deferred deliveries use the recorded group.
        if (page?["deferredProps"] is JsonObject scheduled)
            foreach (var (group, paths) in scheduled)
                foreach (var path in Strings(paths))
                {
                    At(path)["inertiaType"] = "defer";
                    At(path)["deferGroup"] = group;
                }

        writer.WriteStartObject("props");
        foreach (var (path, entry) in meta) WritePropMetadata(writer, path, entry);
        var remaining = capture.PathLimit - meta.Count;
        foreach (var (path, recorded) in capture.PropMetadata)
        {
            if (remaining == 0) break;
            if (meta.ContainsKey(path)) continue;
            WritePropMetadata(writer, path, recorded);
            remaining--;
        }

        writer.WriteEndObject();

        writer.WriteStartObject("propValues");
        if (props is not null) WritePropValues(writer, capture.PageJson!);
        writer.WriteEndObject();

        static IEnumerable<string> Strings(JsonNode? node) =>
            node is JsonArray array ? array.Select(item => item?.GetValue<string>()).OfType<string>() : [];

    }

    private static readonly string[] NullByDefault = ["inertiaType", "deferGroup", "mergeDirection"];
    private static readonly string[] FalseByDefault = ["reset", "once", "live", "deepMerge", "shared", "rescued"];

    // An entry's own fields in order, then each field it lacks with its default.
    private static void WritePropMetadata(Utf8JsonWriter writer, string path, Dictionary<string, JsonNode?> entry)
    {
        writer.WritePropertyName(path);
        writer.WriteStartObject();
        foreach (var (name, value) in entry)
        {
            writer.WritePropertyName(name);
            WriteNode(writer, value);
        }

        foreach (var name in NullByDefault)
        {
            if (!entry.ContainsKey(name)) writer.WriteNull(name);
        }

        foreach (var name in FalseByDefault)
        {
            if (!entry.ContainsKey(name)) writer.WriteBoolean(name, false);
        }

        writer.WriteEndObject();
    }

    private void WriteHeaders(Utf8JsonWriter writer, string name, IHeaderDictionary headers)
    {
        writer.WriteStartObject(name);
        if (_options.MetadataOnly)
        {
            writer.WriteEndObject();
            return;
        }
        foreach (var (header, value) in headers)
        {
            var text = value.ToString();
            var nameLower = header.ToLowerInvariant();
            writer.WriteString(nameLower, nameLower is "x-inertia-held-props" or "x-inertia-prop-tags" || IsSensitive(header) ? Redacted : nameLower switch
            {
                "referer" or "location" or "content-location" or "x-inertia-location" or "x-inertia-redirect" => RedactUrl(text),
                "link" => RedactLinks(text),
                "refresh" => RedactRefresh(text),
                _ => text,
            });
        }

        writer.WriteEndObject();
    }

    private string RedactLinks(string text)
    {
        var result = new StringBuilder();
        var start = 0;
        while (text.IndexOf('<', start) is var open && open >= 0)
        {
            var close = text.IndexOf('>', open + 1);
            if (close < 0 || text.AsSpan(start, open - start).ContainsAny('?', '#')) return Redacted;
            result.Append(text.AsSpan(start, open + 1 - start)).Append(RedactUrl(text[(open + 1)..close]));
            start = close;
        }

        return text.AsSpan(start).ContainsAny('?', '#') ? Redacted : result.Append(text.AsSpan(start)).ToString();
    }

    private string RedactRefresh(string text)
    {
        var separator = text.IndexOf(';', StringComparison.Ordinal);
        if (separator < 0) return text.AsSpan().ContainsAny('?', '#') ? Redacted : text;
        var equals = text.IndexOf('=', separator + 1);
        if (equals < 0 || !text.AsSpan(separator + 1, equals - separator - 1).Trim().Equals("url", StringComparison.OrdinalIgnoreCase)) return Redacted;
        var target = text[(equals + 1)..].Trim();
        if (target.Length > 0 && target[0] is '\'' or '"')
        {
            if (target.Length < 2 || target[^1] != target[0]) return Redacted;
            return text[..(equals + 1)] + target[0] + RedactUrl(target[1..^1]) + target[0];
        }

        return text[..(equals + 1)] + RedactUrl(target);
    }

    private string RedactUrl(string url)
    {
        // Strip userinfo only from the authority, keeping the original encoding of paths and queries.
        if (url.Contains('@', StringComparison.Ordinal))
        {
            var start = url.IndexOf("//", StringComparison.Ordinal);
            if (start == 0 || (start > 0 && url[start - 1] == ':' && !url.AsSpan(0, start).ContainsAny('/', '?', '#')))
            {
                start += 2;
                var authority = url.AsSpan(start);
                var end = authority.IndexOfAny('/', '?', '#');
                if (end >= 0) authority = authority[..end];
                var at = authority.LastIndexOf('@');
                if (at >= 0) url = url.Remove(start, at + 1);
            }
        }

        var fragmentStart = url.IndexOf('#', StringComparison.Ordinal);
        // A redirect fragment can carry credentials, including a hash router's own query.
        if (fragmentStart >= 0 && url.AsSpan(fragmentStart + 1).IndexOfAny("=?&%") >= 0)
        {
            url = url[..fragmentStart];
            fragmentStart = -1;
        }

        var queryStart = url.IndexOf('?', StringComparison.Ordinal);
        if (queryStart < 0 || (fragmentStart >= 0 && fragmentStart < queryStart)) return url;
        var queryEnd = fragmentStart < 0 ? url.Length : fragmentStart;
        var query = QueryHelpers.ParseQuery(url[queryStart..queryEnd]);
        var changed = false;
        foreach (var (key, values) in query)
        {
            // Authentication redirects often wrap another URL (ReturnUrl). Treat its parameters as
            // opaque instead of recursively decoding attacker-controlled nesting.
            if (!IsSensitive(key) && !ContainsNestedUrl(values)) continue;
            query[key] = Redacted;
            changed = true;
        }

        return changed ? url[..queryStart] + QueryString.Create(query).ToUriComponent() + url[queryEnd..] : url;
    }

    private static bool ContainsNestedUrl(StringValues values)
    {
        foreach (var value in values)
        {
            if (value is null) continue;
            if (value.AsSpan().ContainsAny('?', '#') && value.Contains('=', StringComparison.Ordinal)) return true;
            if (value.Contains('@', StringComparison.Ordinal) && value.Contains("//", StringComparison.Ordinal)) return true;
        }

        return false;
    }

    private void WriteBody(Utf8JsonWriter writer, string name, Body body)
    {
        writer.WriteStartObject(name);
        writer.WriteString("status", body.Status);
        if (body.Reason is { } reason)
        {
            writer.WriteString("reason", reason);
        }

        if (body.Status == "present")
        {
            writer.WritePropertyName("value");
            if (body.PageJson is { } json)
            {
                var reader = new Utf8JsonReader(json);
                reader.Read();
                CopyRedacted(ref reader, writer, pageUrl: true);
            }
            else WriteRedacted(writer, body.Node);
        }

        writer.WriteEndObject();
    }

    // The page's top-level props, each copied with sensitive values replaced (the whole value of a sensitive prop).
    private void WritePropValues(Utf8JsonWriter writer, byte[] page)
    {
        var reader = new Utf8JsonReader(page);
        while (reader.Read())
        {
            if (reader.CurrentDepth != 1 || reader.TokenType != JsonTokenType.PropertyName || !reader.ValueTextEquals("props"u8)) continue;
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString()!;
                writer.WritePropertyName(name);
                reader.Read();
                if (IsSensitive(name))
                {
                    writer.WriteStringValue(Redacted);
                    reader.Skip();
                }
                else CopyRedacted(ref reader, writer);
            }

            return;
        }
    }

    // Copies the value the reader is on, as WriteRedacted writes the same value parsed: the values of sensitive keys replaced anywhere in it
    // and, for the page itself, its own url redacted.
    private void CopyRedacted(ref Utf8JsonReader reader, Utf8JsonWriter writer, bool pageUrl = false)
    {
        var depth = reader.CurrentDepth;
        while (true)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    writer.WriteStartObject();
                    break;
                case JsonTokenType.EndObject:
                    writer.WriteEndObject();
                    break;
                case JsonTokenType.StartArray:
                    writer.WriteStartArray();
                    break;
                case JsonTokenType.EndArray:
                    writer.WriteEndArray();
                    break;
                case JsonTokenType.PropertyName:
                    var name = reader.GetString()!;
                    writer.WritePropertyName(name);
                    reader.Read();
                    if (IsSensitive(name))
                    {
                        writer.WriteStringValue(Redacted);
                        reader.Skip();
                        break;
                    }

                    if (pageUrl && reader.CurrentDepth == depth + 1 && reader.TokenType == JsonTokenType.String && name == "url")
                    {
                        writer.WriteStringValue(RedactUrl(reader.GetString()!));
                        break;
                    }

                    continue; // the value: copied as it is reached
                case JsonTokenType.String:
                    if (reader.ValueIsEscaped) writer.WriteStringValue(reader.GetString());
                    else writer.WriteStringValue(reader.ValueSpan);

                    break;
                case JsonTokenType.Number:
                    writer.WriteRawValue(reader.ValueSpan, skipInputValidation: true);
                    break;
                case JsonTokenType.True:
                    writer.WriteBooleanValue(true);
                    break;
                case JsonTokenType.False:
                    writer.WriteBooleanValue(false);
                    break;
                default:
                    writer.WriteNullValue();
                    break;
            }

            if (reader.CurrentDepth == depth && reader.TokenType is not (JsonTokenType.StartObject or JsonTokenType.StartArray)) return;
            reader.Read();
        }
    }

    // Writes the tree with the values of sensitive keys replaced anywhere in it, without copying or changing the nodes.
    private void WriteRedacted(Utf8JsonWriter writer, JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                writer.WriteStartObject();
                foreach (var (key, value) in obj)
                {
                    writer.WritePropertyName(key);
                    if (IsSensitive(key)) writer.WriteStringValue(Redacted);
                    else WriteRedacted(writer, value);
                }

                writer.WriteEndObject();
                break;
            case JsonArray array:
                writer.WriteStartArray();
                foreach (var item in array)
                {
                    WriteRedacted(writer, item);
                }

                writer.WriteEndArray();
                break;
            default:
                WriteNode(writer, node);
                break;
        }
    }

    private static void WriteNode(Utf8JsonWriter writer, JsonNode? node)
    {
        if (node is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            node.WriteTo(writer);
        }
    }

    private static void WriteStringOrNull(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(name);
        }
        else
        {
            writer.WriteString(name, value);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Inertia DevTools recording is enabled outside Development, but its read API returns 404 because InertiaDevToolsOptions.Authorize is not set. Set InertiaDevToolsOptions.Authorize to allow readers.")]
    private static partial void LogNoReader(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Inertia DevTools could not record the request to {Path}.")]
    private static partial void LogRecordingFailed(ILogger logger, Exception exception, PathString path);

    private sealed record Stored(string Id, string Tab, string? Component, string RequestType, DateTimeOffset At, byte[] Json, Range SummaryRange, long Sequence)
    {
        internal ReadOnlyMemory<byte> Summary => Json.AsMemory(SummaryRange);
        internal long Size => Json.LongLength;
    }

    private readonly record struct Body(string Status, string? Reason = null, JsonNode? Node = null, byte[]? PageJson = null)
    {
        public static Body Page(byte[] json) => new("present", PageJson: json);

        public static Body Empty => new("empty");

        public static Body Omitted(string reason) => new("omitted", reason);

        public static Body Json(JsonNode? node) => new("present", Node: node);
    }
}
