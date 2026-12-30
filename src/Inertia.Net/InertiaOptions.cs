using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net;

/// <summary>Inertia.Net configuration, set with <see cref="InertiaServiceCollectionExtensions.AddInertia(Microsoft.Extensions.DependencyInjection.IServiceCollection, string, Action{InertiaOptions})"/>.</summary>
public sealed class InertiaOptions
{
    /// <summary>Share pending reads of an immutable remote store by key on this instance. Off by default; configure on the default mount.</summary>
    public bool SharePendingCacheReads { get; set; }

    /// <summary>Optionally transforms a component name before rendering and page-file checks. Returning null keeps the original name.</summary>
    public Func<string, string?>? ComponentTransformer { get; set; }

    internal Dictionary<string, object?> SharedProps { get; } = new(StringComparer.Ordinal);

    // Changes whenever SharedProps does, so a cache of its keys (the encoded sharedProps list) is not served after a late Share().
    internal int SharedPropsVersion;

    // The value types of typed factory shares, for the TypeScript declarations.
    internal Dictionary<string, Type> SharedPropTypes { get; } = new(StringComparer.Ordinal);

    /// <summary>The mount these options belong to; null for the default mount.</summary>
    internal string? Mount { get; set; }

    /// <summary>The root view rendered on the first (non-Inertia) visit, relative to the content root. Default <c>app.html</c>.</summary>
    public string RootView { get; set; } = "app.html";

    /// <summary>The id of the root element and the <c>data-page</c> script. Default <c>app</c>.</summary>
    public string RootElementId { get; set; } = "app";

    /// <summary>
    /// The asset version. Null means a hash of the Vite manifest (<c>""</c> when there is none),
    /// unless <see cref="VersionResolver"/> returns one.
    /// </summary>
    public string? Version { get; set; }

    /// <summary>Resolves the asset version per request; wins over <see cref="Version"/> when it returns non-null.</summary>
    public Func<HttpContext, string?>? VersionResolver { get; set; }

    /// <summary>
    /// Answers partial reloads (polls, live and deferred props, infinite scroll) from pages opened before a deploy, instead of with a 409 that
    /// the client ignores for background requests, which leaves such a page without updates. The page keeps its old version, so the next
    /// full visit still loads the new assets, and a handler that renders another component than the client's is still answered with the 409.
    /// Default false: the old page can receive a prop whose shape the deploy changed.
    /// </summary>
    public bool AnswerReloadsFromOldVersions { get; set; }

    /// <summary>
    /// Writes a small inline script into the first visit's HTML that requests the page's deferred props while the app's JavaScript is
    /// still loading. Needs the <c>inertia-props.ts</c> client helper, which hands the responses to Inertia: without it every deferred
    /// group is requested twice. The script goes before the first head or Vite tag, with the <see cref="CspNonce"/>. Default false.
    /// </summary>
    public bool FetchDeferredPropsEarly { get; set; }

    /// <summary>When early requests are enabled, allows a deferred group (comma-separated prop names) to be requested
    /// before the application starts. Return false for visits that depend on application headers or hooks.</summary>
    public Func<HttpContext, string, bool>? AllowEarlyFetch { get; set; }

    /// <summary>Encrypts the browser history state of every page.</summary>
    public bool EncryptHistory { get; set; }

    /// <summary>Sends every validation message per field instead of only the first.</summary>
    public bool WithAllErrors { get; set; }

    /// <summary>Emits integers beyond ±(2^53−1) as <c>{"$bigint":"..."}</c> and sets <c>preserveBigIntegers</c>.</summary>
    public bool PreserveBigIntegers { get; set; }

    /// <summary>
    /// Writes the page JSON of the first visit's HTML with JSON's own short escapes, escaping only <c>&lt;</c> (as <c>\u003C</c>), which
    /// keeps the script element closed. Default false: <c>&lt;</c>, <c>&gt;</c>, <c>&amp;</c>, <c>'</c>, <c>"</c>, <c>+</c> and
    /// <c>/</c> are written as six-byte <c>\uXXXX</c> escapes. Turning it on makes rich pages up to a third smaller and cheaper to
    /// write; leave it off when a custom root view puts the page JSON in an HTML attribute rather than the script element.
    /// </summary>
    public bool CompactHtmlPageJson { get; set; }

    /// <summary>
    /// Write plain string props longer than 256 Ki UTF-16 code units in smaller segments to limit
    /// temporary buffer reservations. Off by default. Custom string converters still receive the full string.
    /// </summary>
    public bool SegmentLargeStrings { get; set; }

    /// <summary>Report page JSON larger than this many bytes via <c>inertia.page.over_budget</c>.
    /// No response is rejected or truncated. Null disables reporting (default).</summary>
    public int? PageSizeBudgetBytes { get; set; }

    /// <summary>Lists the top-level shared prop keys in <c>sharedProps</c>. Default true.</summary>
    public bool ExposeSharedPropKeys { get; set; } = true;

    /// <summary>
    /// Returns the request's Content Security Policy nonce, for example the one a security-headers middleware generated. When it returns a
    /// value, every script and stylesheet tag Inertia.Net writes (the page script, the Vite tags, the React refresh preamble and the prefetch
    /// script) carries <c>nonce="..."</c>. The value must be a base64 or base64url string. Null (the default) writes no nonce.
    /// </summary>
    public Func<HttpContext, string?>? CspNonce { get; set; }

    /// <summary>
    /// Turns a redirect to another origin, answered to an Inertia request, into a <c>409</c> with <c>X-Inertia-Location</c>, so the client
    /// makes a full page visit instead of following the redirect with XHR (which the browser blocks without CORS). Prefetch requests are
    /// left alone. Default true.
    /// </summary>
    public bool ConvertExternalRedirects { get; set; } = true;

    /// <summary>
    /// The <c>Cache-Control</c> of page responses that set none, so a proxy or CDN never applies a lifetime of its own to one visitor's
    /// page. Pages the output cache may store are left alone. Null sends no header. Default <c>no-cache, private</c>.
    /// </summary>
    public string? DefaultCacheControl { get; set; } = "no-cache, private";

    /// <summary>
    /// Runs after a stale <c>X-Inertia-Version</c> has been answered with the 409 (status, <c>X-Inertia-Location</c> and version
    /// headers already set), before the response starts. Use it to log, count or change the response. Null (the default) does nothing.
    /// </summary>
    public Func<HttpContext, Task>? OnVersionChange { get; set; }

    /// <summary>
    /// Replaces the redirect back that an Inertia request answered with an empty 200 gets. The delegate sets the response, for example
    /// a redirect elsewhere; a response it leaves as an empty 200 is sent as it is. Null (the default) redirects back.
    /// </summary>
    public Func<HttpContext, Task>? OnEmptyResponse { get; set; }

    /// <summary>
    /// The error key that a request rejected as too large (413, for example over Kestrel's <c>MaxRequestBodySize</c>) is reported under:
    /// an Inertia form is redirected back with this error, and a <c>useHttp</c> request gets a 422, instead of the client showing a
    /// raw 413. Null leaves the 413 as it is. Default <c>"upload"</c>.
    /// </summary>
    public string? RequestTooLargeErrorKey { get; set; } = "upload";

    /// <summary>The message for <see cref="RequestTooLargeErrorKey"/>. Default <c>"The upload is too large."</c></summary>
    public string RequestTooLargeMessage { get; set; } = "The upload is too large.";

    /// <summary>Returns the page <c>url</c>. Null (the default) uses PathBase, Path and QueryString, e.g. <c>/app/users?page=2</c>.</summary>
    public Func<HttpContext, string>? UrlResolver { get; set; }

    /// <summary>Where the page components live, for the Development check that a rendered component exists.</summary>
    public InertiaPagesOptions Pages { get; } = new();

    /// <summary>TypeScript declarations for typed page props, shared props and flash data, written in Development.</summary>
    public InertiaTypeScriptOptions TypeScript { get; } = new();

    /// <summary>Vite integration settings.</summary>
    public ViteOptions Vite { get; } = new();

    /// <summary>Server-side rendering settings.</summary>
    public SsrOptions Ssr { get; } = new();

    /// <summary>Where flash data, errors and history flags are kept across redirects.</summary>
    public InertiaStateOptions State { get; } = new();

    /// <summary>Defaults for pagination request binding.</summary>
    public PaginationOptions Pagination { get; } = new();

    /// <summary>Prop resolution settings.</summary>
    public InertiaPropsOptions Props { get; } = new();

    /// <summary>Server-managed head tags (see <see cref="InertiaHead"/>).</summary>
    public InertiaHeadOptions Head { get; } = new();

    /// <summary>Shares a prop with every page. Page props with the same key win.</summary>
    public InertiaOptions Share(string key, object? value)
    {
        ArgumentNullException.ThrowIfNull(key);
        SharedProps[key] = value;
        SharedPropTypes.Remove(key);
        Interlocked.Increment(ref SharedPropsVersion);
        return this;
    }

    /// <summary>Shares a prop computed per request. Page props with the same key win.</summary>
    public InertiaOptions Share(string key, Func<HttpContext, object?> factory)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(factory);
        SharedProps[key] = factory;
        SharedPropTypes.Remove(key);
        Interlocked.Increment(ref SharedPropsVersion);
        return this;
    }

    /// <summary>
    /// Shares a prop computed per request, typed as <typeparamref name="T"/> in the generated TypeScript declarations
    /// (<see cref="TypeScript"/>). Page props with the same key win.
    /// </summary>
    public InertiaOptions Share<T>(string key, Func<HttpContext, T> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        Share(key, context => (object?)factory(context));
        SharedPropTypes[key] = typeof(T);
        return this;
    }

    /// <summary>
    /// Shares <c>{ policy: true|false }</c> under <paramref name="key"/>: whether the current user passes each authorization
    /// <paramref name="policies"/> entry (<c>IAuthorizationService.AuthorizeAsync(user, policy)</c>), checked when the page renders, so a
    /// partial reload that leaves the key out checks nothing. Typed as <c>Record&lt;string, boolean&gt;</c> in the generated TypeScript.
    /// Needs <c>services.AddAuthorization(...)</c> with the policies. Example: <c>o.ShareAbilities("can", "Admin", "Todos.Edit")</c>.
    /// </summary>
    public InertiaOptions ShareAbilities(string key, params string[] policies)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(policies);
        string[] names = [.. policies];
        Share(key, context => Inertia.Prop(async cancellationToken =>
        {
            var authorization = context.RequestServices.GetRequiredService<IAuthorizationService>();
            var abilities = new InertiaProps();
            foreach (var policy in names)
            {
                cancellationToken.ThrowIfCancellationRequested();
                abilities[policy] = (await authorization.AuthorizeAsync(context.User, policy)).Succeeded;
            }

            return abilities;
        }));
        SharedPropTypes[key] = typeof(Dictionary<string, bool>);
        return this;
    }
}

/// <summary>Vite integration settings.</summary>
public sealed class ViteOptions
{
    /// <summary>The web root that contains the build directory and the hot file. Default <c>wwwroot</c>.</summary>
    public string PublicDirectory { get; set; } = "wwwroot";

    /// <summary>The Vite build output directory, relative to <see cref="PublicDirectory"/>. Default <c>build</c>.</summary>
    public string BuildDirectory { get; set; } = "build";

    /// <summary>The manifest path, relative to the content root. Null means <c>{PublicDirectory}/{BuildDirectory}/.vite/manifest.json</c>.</summary>
    public string? ManifestPath { get; set; }

    /// <summary>The file the Vite dev server writes its URL to, relative to the content root. Null means <c>{PublicDirectory}/hot</c>.</summary>
    public string? HotFilePath { get; set; }

    /// <summary>The Vite dev server origin, e.g. <c>http://localhost:5173</c>. When set, the dev server tags are always rendered and the hot file is not consulted.</summary>
    public string? DevServerUrl { get; set; }

    /// <summary>Replaces <c>{PathBase}/{BuildDirectory}</c> as the URL prefix of built assets, e.g. <c>https://cdn.example.com/build</c>.</summary>
    public string? AssetBaseUrl { get; set; }

    /// <summary>
    /// Prefetches the code-split chunks the entries can load later (their dynamic imports, such as lazily resolved page components) once
    /// the page has loaded, at low priority, so the next navigation does not wait for them. Default <see cref="VitePrefetch.None"/>.
    /// Production tags only.
    /// </summary>
    public VitePrefetch Prefetch { get; set; }

    /// <summary>
    /// Limits prefetch to these Vite manifest keys and their static imports and stylesheets. Keys must be reachable from the rendered
    /// entries through dynamic imports. Null (the default) prefetches all reachable chunks; an empty list prefetches none.
    /// Has no effect when <see cref="Prefetch"/> is <see cref="VitePrefetch.None"/>.
    /// </summary>
    public string[]? PrefetchEntries { get; set; }

    /// <summary>
    /// Restricts prefetch to manifest keys selected for the current Inertia component, within <see cref="PrefetchEntries"/>.
    /// When configured, a missing component or a null or empty result disables prefetch for that page. Results are cached
    /// by component and must not depend on the request. Default null (no additional restriction).
    /// </summary>
    public Func<string, string[]?>? PrefetchEntriesForPage { get; set; }

    /// <summary>Maximum distinct files to prefetch per tag set, including stylesheets. Default unlimited; zero disables prefetch.</summary>
    public int PrefetchMaxFiles { get; set; } = int.MaxValue;

    /// <summary>
    /// Adds <c>integrity</c> (subresource integrity) to the production script, stylesheet and modulepreload tags, from the
    /// <c>integrity</c> member that a Vite plugin such as <c>vite-plugin-manifest-sri</c> writes on each manifest chunk. A file without
    /// one gets no attribute. Default <c>false</c>.
    /// </summary>
    public bool Integrity { get; set; }

    /// <summary>Maps the rendered component to a Vite manifest key for module preloading on the first HTML visit. Return null to skip a page.</summary>
    public Func<string, string?>? PageModule { get; set; }

    /// <summary>
    /// Also preload static JavaScript dependencies of the current <see cref="PageModule"/>. Leaves CSS loading and ordering
    /// to Vite. Inspects at most 256 import references per page. Default false.
    /// </summary>
    public bool PreloadPageImports { get; set; }

    /// <summary>
    /// In Development, starts the Vite dev server with the app: runs the package's <c>dev</c> script (<c>npm run dev</c>, or bun, pnpm or
    /// yarn when their lock file is in the content root) in the content root, waits up to 30 seconds for the hot file, logs its output and
    /// stops it with the app, so <c>dotnet watch</c> alone serves a hot-reloading page. Nothing starts when the dev server already runs
    /// (a live hot file), when <see cref="DevServerUrl"/> is set, or outside Development. Default false.
    /// </summary>
    public bool StartDevServer { get; set; }

    /// <summary>How many chunks <see cref="VitePrefetch.Waterfall"/> downloads at a time. Default 3.</summary>
    public int PrefetchConcurrency { get; set; } = 3;
}

/// <summary>How <see cref="ViteOptions.Prefetch"/> downloads the chunks.</summary>
public enum VitePrefetch
{
    /// <summary>No prefetching.</summary>
    None,

    /// <summary>A few chunks at a time (<see cref="ViteOptions.PrefetchConcurrency"/>), each finished download starting the next.</summary>
    Waterfall,

    /// <summary>Every chunk at once.</summary>
    Aggressive,
}

/// <summary>How a page uses server-side rendering.</summary>
public enum SsrMode : byte // a byte keeps InertiaResult and InertiaRootViewContext within their existing object size
{
    /// <summary>The page is rendered on the client only.</summary>
    Disabled,

    /// <summary>The page is server-side rendered when possible and falls back to client-side rendering on any SSR failure.</summary>
    Preferred,

    /// <summary>
    /// The page must be server-side rendered: any SSR failure (including a skipped render, e.g. an open circuit or a missing bundle)
    /// throws <see cref="InertiaSsrException"/> before the first byte of the response is written.
    /// </summary>
    Required,
}

/// <summary>Server-side rendering settings. Read once at startup; changes after the app starts are ignored.</summary>
public sealed class SsrOptions
{
    /// <summary>Require HTTPS for non-loopback URLs, reject URL credentials, queries and fragments,
    /// and require a restricted environment, readiness output and an absolute executable for managed Node.</summary>
    public bool StrictConfiguration { get; set; }

    /// <summary>Suppress render failure details, child output and process arguments in adapter logs.
    /// Application callbacks, embedded engine logs and thrown exceptions need their own policy.</summary>
    public bool ReduceLogDetails { get; set; }

    /// <summary>Anonymous app-relative page rendered once per new embedded worker or managed instance. Null disables worker warmup. No HTML is cached.</summary>
    public string? WorkerWarmupPath { get; set; }

    /// <summary>Deadline for a worker warmup batch, including the anonymous request. Default 10 seconds.</summary>
    public TimeSpan WorkerWarmupTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Experimental embedded worker sizing. Null (default) keeps the engine's fixed worker count.</summary>
    public SsrAdaptivePoolOptions? ExperimentalAdaptivePool { get; set; }

    internal SsrWorkerWarmup? Warmup { get; set; }
    internal string? WorkerMount { get; set; }
    internal SsrWorkerLimiter? WorkerLimiter { get; set; }
    internal long WorkerGeneration;

    /// <summary>
    /// Receives failed render diagnostics before fallback or a Required-mode exception. Keep this callback thread-safe.
    /// Callback failures are logged and do not change the page response. Details may contain secrets.
    /// </summary>
    public Action<SsrRenderFailed>? OnRenderFailed { get; set; }

    /// <summary>The default SSR server URL, used when <see cref="Urls"/> is empty.</summary>
    public const string DefaultUrl = "http://127.0.0.1:13714";

    /// <summary>
    /// Whether first visits are server-side rendered. Default <see cref="SsrMode.Disabled"/>. <see cref="SsrMode.Disabled"/> is a kill
    /// switch: a per-response <see cref="InertiaResult.WithSsr"/> cannot turn SSR back on.
    /// </summary>
    public SsrMode Mode { get; set; }

    /// <summary>
    /// The SSR server base URLs. Empty (the default) means <see cref="DefaultUrl"/>. With several URLs each render goes to the server with
    /// the fewest renders in flight whose circuit is closed. Not used with <see cref="UseNodeProcess"/>, whose instances listen on
    /// <see cref="SsrNodeProcessOptions.BasePort"/> and up.
    /// </summary>
    public IList<string> Urls { get; } = [];

    /// <summary>
    /// The total render deadline, covering the wait for a free render slot and the HTTP call. Default 5 seconds;
    /// <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> disables it.
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The deadline for establishing a connection to an SSR server. Default 5 seconds, independent of the total render deadline.
    /// Must be positive, or <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> to disable it.
    /// </summary>
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Maximum SSR response body size in bytes, including error responses. Default 16 MiB. Must be positive.</summary>
    public long MaxResponseBytes { get; set; } = 16 * 1024 * 1024;

    /// <summary>Pages whose JSON is larger than this many bytes are rendered on the client instead of being sent to the SSR server. Default 2 MiB.</summary>
    public long MaxPageBytes { get; set; } = 2 * 1024 * 1024;

    /// <summary>
    /// If set (relative to the content root, or absolute), SSR is skipped while this file does not exist, unless the Vite dev server is running.
    /// Point it at the built SSR bundle, e.g. <c>bootstrap/ssr/ssr.mjs</c>.
    /// </summary>
    public string? BundlePath { get; set; }

    /// <summary>
    /// Request paths (<c>Request.Path</c>, without PathBase) that are never server-side rendered, unless the response sets its own mode with
    /// <see cref="InertiaResult.WithSsr"/>. Case-insensitive exact match, or a trailing <c>*</c> for a prefix match, e.g. <c>/admin/*</c>.
    /// </summary>
    public IList<string> ExcludePaths { get; } = [];

    /// <summary>Limits on concurrent renders per SSR server.</summary>
    public SsrConcurrencyOptions Concurrency { get; } = new();

    /// <summary>Stops sending renders to an SSR server that keeps failing, and probes it again after a pause.</summary>
    public SsrCircuitBreakerOptions CircuitBreaker { get; } = new();

    /// <summary>Keeps rendered HTML (in memory by default), keyed by the page JSON, so an identical page is not rendered twice. Off by default.</summary>
    public SsrCacheOptions Cache { get; } = new();

    /// <summary>The managed Node SSR process settings; null (the default) when the SSR servers run on their own. Set by <see cref="UseNodeProcess"/>.</summary>
    public SsrNodeProcessOptions? NodeProcess { get; private set; }

    /// <summary>
    /// Has the app start and supervise <c>node {bundle}</c> itself (restarted on crash or when it stops answering, stopped with the app),
    /// and sets <see cref="Mode"/> to <see cref="SsrMode.Preferred"/> when it is <see cref="SsrMode.Disabled"/>.
    /// Nothing is spawned while the Vite dev server runs: SSR then goes through the dev server.
    /// Occupied ports prevent startup. Shutdown stops the owned process trees.
    /// </summary>
    public SsrOptions UseNodeProcess(Action<SsrNodeProcessOptions>? configure = null)
    {
        if (Mode == SsrMode.Disabled)
        {
            Mode = SsrMode.Preferred;
        }

        NodeProcess ??= new();
        configure?.Invoke(NodeProcess);
        return this;
    }

    /// <summary>Creates the in-process renderer set by an engine package; null when renders go to SSR servers.</summary>
    internal Func<IServiceProvider, ISsrEngine>? EngineFactory { get; private set; }

    /// <summary>The engine package's configuration method, for validation messages (for instance <c>UseQuickJs</c>).</summary>
    internal string? EngineMethod { get; private set; }

    /// <summary>Renders that the engine runs at once (its workers), which caps its render slots; null when only <see cref="SsrConcurrencyOptions.MaxActive"/> does.</summary>
    internal int? EngineCapacity { get; private set; }

    /// <summary>
    /// Renders in the app's process with the engine <paramref name="factory"/> creates; sets <see cref="Mode"/> as <see cref="UseNodeProcess"/> does.
    /// With <paramref name="capacity"/>, the engine's render slots are at most that many, so renders beyond it wait in the gateway's queue
    /// (<see cref="SsrConcurrencyOptions.MaxQueued"/>, <see cref="SsrConcurrencyOptions.QueueTimeout"/>) instead of inside the engine.
    /// </summary>
    internal SsrOptions UseEngine(string method, Func<IServiceProvider, ISsrEngine> factory, int? capacity = null)
    {
        if (Mode == SsrMode.Disabled)
        {
            Mode = SsrMode.Preferred;
        }

        EngineMethod = method;
        EngineFactory = factory;
        EngineCapacity = capacity;
        return this;
    }
}

/// <summary>Limits on concurrent SSR renders, per SSR server and per app instance.</summary>
public sealed class SsrConcurrencyOptions
{
    /// <summary>Renders in flight per SSR server. Default 8; 0 disables the limit (and the queue).</summary>
    public int MaxActive { get; set; } = 8;

    /// <summary>Visitor renders waiting for a slot per SSR server. Default 32. Background work has a separate bounded queue.</summary>
    public int MaxQueued { get; set; } = 32;

    /// <summary>
    /// How long a visitor render waits for a slot (within <see cref="SsrOptions.Timeout"/>). Default 250 ms.
    /// Background renders can wait until their render deadline.
    /// </summary>
    public TimeSpan QueueTimeout { get; set; } = TimeSpan.FromMilliseconds(250);
}

/// <summary>
/// Circuit breaker settings. Only failures that affect every page open the circuit (connection errors, timeouts, unstructured HTTP
/// errors, malformed responses); a component's own render error, an oversized response, overload and client aborts never do.
/// </summary>
public sealed class SsrCircuitBreakerOptions
{
    /// <summary>Whether the circuit breaker is used. Default true.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Consecutive failures that open the circuit. Default 5.</summary>
    public int FailureThreshold { get; set; } = 5;

    /// <summary>How long an open circuit skips the server before one render probes it again. Default 10 seconds.</summary>
    public TimeSpan BreakDuration { get; set; } = TimeSpan.FromSeconds(10);
}

/// <summary>
/// The SSR response cache. A render is a function of the page JSON (component, props, url, version and the other page fields), so a page
/// whose JSON is byte-for-byte the same as one rendered within <see cref="Duration"/> reuses that HTML without a call to the SSR server.
/// It pays off for pages many visitors see identically (anonymous landing, catalog and article pages); pages with per-user props make one
/// entry per user. Disabled while the Vite dev server runs. Renders are kept in the <see cref="IInertiaCacheStore"/>; clear them with
/// <see cref="IInertiaCache.ClearSsrAsync"/>.
/// </summary>
public sealed class SsrCacheOptions
{
    /// <summary>
    /// On Redis and PostgreSQL, read the render and its invalidation generation together. Saves a round trip
    /// on misses and refreshes at the cost of a larger hit query. Off by default. Pending read sharing takes precedence.
    /// </summary>
    public bool CombineReads { get; set; }

    /// <summary>A stable deployment or renderer build identifier. Set once at startup to isolate renders and public output across deployments.</summary>
    public string? RenderRevision { get; set; }

    /// <summary>After a failed render fill, allow waiters one shared retry within their original deadlines instead of independent retries.</summary>
    public bool ShareRecovery { get; set; }

    /// <summary>Optional hard entry count for the private render store. At capacity, prefer evicting entries never read.</summary>
    public int? MaxEntries { get; set; }

    /// <summary>Charge estimated entry, key and tag index costs against the private byte budget.</summary>
    public bool AccountForOverhead { get; set; }

    /// <summary>Use second-visit admission on matching requests only. May save memory on one-offs but loses hits on twice-visited pages.</summary>
    public Func<Microsoft.AspNetCore.Http.HttpContext, bool>? AdmitOnRepeat { get; set; }

    /// <summary>
    /// How long a render is reused. Default <see cref="TimeSpan.Zero"/>: no caching, unless a response sets its own duration with
    /// <see cref="InertiaResult.WithSsrCache(TimeSpan)"/>.
    /// </summary>
    public TimeSpan Duration { get; set; }

    /// <summary>
    /// How long a render past <see cref="Duration"/> is still served (stale-while-revalidate): the request that reads it gets it at once,
    /// and the page is rendered again after its response has been sent. One refresh runs per page and app instance at a time; one that
    /// fails keeps the stale render. Default <see cref="TimeSpan.Zero"/>: a render is reused for <see cref="Duration"/> only.
    /// Per response: <see cref="InertiaResult.WithSsrCache(TimeSpan, TimeSpan)"/>.
    /// </summary>
    public TimeSpan StaleFor { get; set; }

    /// <summary>
    /// Whether a page with no cached render is rendered after its response instead of during it. In <see cref="SsrMode.Preferred"/> mode
    /// the request that misses gets the client-rendered page at once, and the page is rendered and cached once that response has been
    /// sent, like a stale refresh: one render per page and app instance at a time, within <see cref="RefreshMaxPendingBytes"/>. The
    /// requests that follow get the cached render. <see cref="SsrMode.Required"/> pages always render during the request. Default false.
    /// Per response: <see cref="InertiaResult.WithSsrCache(TimeSpan, TimeSpan, bool)"/>.
    /// </summary>
    public bool RenderBehind { get; set; }

    /// <summary>
    /// Concrete app-relative URLs, each starting with <c>/</c> and optionally including a query. After startup, anonymous requests
    /// warm these URLs up to <see cref="PrewarmConcurrency"/> at a time. Each URL that returns a cache-enabled SSR page is eligible, including responses that enable
    /// caching with <see cref="InertiaResult.WithSsrCache(TimeSpan)"/>. Use <see cref="IInertiaSsrPrewarmer"/> to warm URLs on demand.
    /// Empty by default.
    /// </summary>
    public IList<string> PrewarmPaths { get; } = [];

    /// <summary>Renew configured URLs without visitor traffic. Default false (startup only).</summary>
    public bool AutoPrewarm { get; set; }

    /// <summary>How early to renew before freshness expires. Default zero (at expiry).</summary>
    public TimeSpan RefreshAhead { get; set; }

    /// <summary>Maximum extra random lead. Default zero. Ignored at zero lead; combined lead is capped at half the lifetime.</summary>
    public TimeSpan RefreshJitter { get; set; }

    /// <summary>Warm configured URLs after a successful SSR clear, even without recurring renewal. Default false.</summary>
    public bool RewarmAfterClear { get; set; }

    /// <summary>Maximum simultaneous configured visits across all mounts. Set on the default mount. Default two.</summary>
    public int PrewarmConcurrency { get; set; } = 2;

    /// <summary>Public HTTP or HTTPS origin for configured visits, e.g. https://example.com. Defaults to a server listener.</summary>
    public Uri? PrewarmOrigin { get; set; }

    /// <summary>
    /// The size in bytes of the default store's render cache (HTML head and body); the least recently used renders are evicted beyond
    /// it. Default 64 MiB. Another <see cref="IInertiaCacheStore"/> sets its own limits.
    /// </summary>
    public long MaxBytes { get; set; } = 64 * 1024 * 1024;

    /// <summary>
    /// Host-wide byte limit for page JSON copies held by stale SSR refreshes across all mounts. Set on the default mount.
    /// Defaults to 32 MiB. Null keeps only the existing refresh count limit.
    /// </summary>
    public long? RefreshMaxPendingBytes { get; set; } = 32 * 1024 * 1024;
}

/// <summary>Where the client-side page components live (<see cref="InertiaOptions.Pages"/>).</summary>
public sealed class InertiaPagesOptions
{
    /// <summary>
    /// The pages directory, relative to the content root, e.g. <c>ClientApp/pages</c>. When set, rendering a component in Development
    /// throws <see cref="InvalidOperationException"/> unless <c>{Directory}/{component}{extension}</c> exists for one of
    /// <see cref="Extensions"/>, and names the closest existing component. Null (the default) disables the check. Never checked outside
    /// Development.
    /// </summary>
    public string? Directory { get; set; }

    /// <summary>The page file extensions to look for. Default <c>.tsx</c>, <c>.jsx</c>, <c>.ts</c>, <c>.js</c>, <c>.vue</c>, <c>.svelte</c>.</summary>
    public IList<string> Extensions { get; } = [".tsx", ".jsx", ".ts", ".js", ".vue", ".svelte"];
}

/// <summary>Settings for the Node SSR processes that the app starts and supervises (<see cref="SsrOptions.UseNodeProcess"/>).</summary>
public sealed class SsrNodeProcessOptions
{
    /// <summary>
    /// The SSR bundle, relative to the content root (or absolute). Default: <see cref="SsrOptions.BundlePath"/>, else the first that exists of
    /// <c>ssr/ssr.js</c>, <c>ssr/ssr.mjs</c>, <c>bootstrap/ssr/ssr.js</c>, <c>bootstrap/ssr/ssr.mjs</c>, <c>dist/ssr.js</c>, <c>dist/ssr.mjs</c>.
    /// </summary>
    public string? BundlePath { get; set; }

    /// <summary>The Node executable, a path or a name looked up on <c>PATH</c>. Default <c>node</c>.</summary>
    public string Executable { get; set; } = "node";

    /// <summary>Arguments passed before the bundle path, e.g. <c>--enable-source-maps</c>.</summary>
    public IList<string> Arguments { get; } = [];

    /// <summary>
    /// Whether the processes get all of the app's environment variables. Set it to false to keep secrets in them, such as connection
    /// strings, away from the packages in the SSR bundle: the processes then get only <see cref="Environment"/> and what Node needs from
    /// the system (<c>PATH</c>, the home and temp folders, locale, time zone, <c>NODE_ENV</c>). Default true.
    /// </summary>
    public bool InheritEnvironment { get; set; } = true;

    /// <summary>Extra environment variables for the processes, on top of what <see cref="InheritEnvironment"/> gives them.</summary>
    public IDictionary<string, string?> Environment { get; } = new Dictionary<string, string?>();

    /// <summary>The working directory. Default: the content root.</summary>
    public string? WorkingDirectory { get; set; }

    /// <summary>How long app startup waits for every instance to answer <c>GET /health</c>. Default 10 seconds.</summary>
    public TimeSpan StartupTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Restarts a process when it exits unexpectedly or stops answering, after 1 s, doubling up to 30 s. Default true.</summary>
    public bool RestartOnExit { get; set; } = true;

    /// <summary>
    /// The number of Node processes to run. Default 1. Instance <c>i</c> listens on <see cref="BasePort"/> + <c>i</c> and gets that port in
    /// <c>INERTIA_SSR_PORT</c>; with more than one instance the SSR entry must listen on that variable.
    /// </summary>
    public int Instances { get; set; } = 1;

    /// <summary>The port of the first instance, on 127.0.0.1. Default 13714 (the Inertia SSR server default).</summary>
    public int BasePort { get; set; } = 13714;

    /// <summary>How often a running instance is checked with <c>GET /health</c>. Default 5 seconds.</summary>
    public TimeSpan LivenessInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Consecutive failed liveness checks after which an instance is killed and restarted. Default 3.</summary>
    public int LivenessFailureThreshold { get; set; } = 3;

    /// <summary>
    /// Keeps an instance that also answers on a non-loopback address. Default false: such an instance is stopped, because the Inertia
    /// SSR server serves unauthenticated <c>/render</c> and <c>/shutdown</c> routes. Bind it to loopback instead with
    /// <c>inertia({ ssr: { host: '127.0.0.1' } })</c> in the Vite config.
    /// </summary>
    public bool AllowNetworkExposure { get; set; }

    /// <summary>
    /// A line the Node process prints on standard output once it listens; until it does, an answer on the port is not trusted, since
    /// another local process may have bound the port first and would receive every page's props. Default
    /// <c>Inertia SSR server started.</c>, which <c>createServer</c> from <c>@inertiajs/*/server</c> prints. A custom server must print it
    /// (or set this to the line it prints); null trusts any answer on <c>/health</c>.
    /// </summary>
    public string? ReadyOutput { get; set; } = "Inertia SSR server started.";
}

/// <summary>Settings for the store that carries flash data, errors and history flags across redirects.</summary>
public sealed class InertiaStateOptions
{
    /// <summary>The cookie name (cookie store) or session key (session store). Default <c>.Inertia.State</c> (<c>.Inertia.State.{mount}</c> for a named mount).</summary>
    public string CookieName { get; set; } = DefaultCookieName;

    internal const string DefaultCookieName = ".Inertia.State", DefaultPreviousUrlCookieName = ".Inertia.Previous";

    /// <summary>Remembers successful page GET URLs in a cookie for redirects when Referer is unavailable. Default false.</summary>
    public bool RememberPreviousUrl { get; set; }

    /// <summary>Omit queries when reading or storing the plain previous-URL cookie. Requires <see cref="RememberPreviousUrl"/>.</summary>
    public bool PreviousUrlPathOnly { get; set; }

    /// <summary>Also update the previous URL on same-component partial reloads. Default false; requires <see cref="RememberPreviousUrl"/>.</summary>
    public bool RememberPartialReloads { get; set; }

    /// <summary>The previous-URL session cookie name, used with either state store. Default <c>.Inertia.Previous</c> (<c>.Inertia.Previous.{mount}</c> for a named mount).</summary>
    public string PreviousUrlCookieName { get; set; } = DefaultPreviousUrlCookieName;

    /// <summary>
    /// When state and previous-URL cookies are marked <c>Secure</c>. Default <see cref="CookieSecurePolicy.SameAsRequest"/>; use
    /// <see cref="CookieSecurePolicy.Always"/> for HTTPS-only deployments with trusted scheme forwarding.
    /// </summary>
    public CookieSecurePolicy CookieSecurePolicy { get; set; } = CookieSecurePolicy.SameAsRequest;

    /// <summary>
    /// Lets the cookie store remember, for up to a minute, each state cookie it writes, so the request after a redirect that brings
    /// back exactly that cookie skips Data Protection (about 22% less CPU for a flash or validation-error round trip). Default false.
    /// It only helps when that request reaches the same process. Trade-off: a Data Protection key revoked within that minute can
    /// still read a cookie this process wrote, once.
    /// </summary>
    public bool RememberWrittenCookies { get; set; }

    internal bool UsesSession { get; private set; }

    /// <summary>
    /// Keeps the state in <c>ISession</c> instead of the default encrypted cookie. Needs <c>services.AddSession()</c> and
    /// <c>app.UseSession()</c> before <c>app.UseInertia()</c>.
    /// </summary>
    public InertiaStateOptions UseSession()
    {
        UsesSession = true;
        return this;
    }
}

/// <summary>Prop resolution settings.</summary>
public sealed class InertiaPropsOptions
{
    /// <summary>Elect one shared replacement after a failed fill. Waiters lose their independent retries and can fail or rescue together.</summary>
    public bool ShareCacheRecovery { get; set; }

    /// <summary>Reuse byte-identical integer conversions of immutable private memory or owned local entries. Local admission takes a private copy.</summary>
    public bool ReuseCachedIntegerJson { get; set; }

    /// <summary>Optional hard entry count for the private prop cache. Prefer evicting entries never read. Requires <see cref="CacheMaxBytes"/>.</summary>
    public int? CacheMaxEntries { get; set; }

    /// <summary>Charge estimated entry, key and tag index costs against <see cref="CacheMaxBytes"/>.</summary>
    public bool CacheAccountForOverhead { get; set; }

    /// <summary>
    /// How many <see cref="InertiaProp.Parallel"/> loaders of one render may run at the same time. Default 4; must be positive.
    /// Props that are not marked parallel are resolved one after another.
    /// </summary>
    public int MaxConcurrency { get; set; } = 4;

    /// <summary>
    /// The most bytes of cached props the default cache store keeps, per app instance. When set, cached props go in a private cache
    /// whose least recently used entries are evicted first, as SSR renders do (<see cref="SsrCacheOptions.MaxBytes"/>). The default,
    /// <c>null</c>, keeps them in the app's <c>IMemoryCache</c> with no bound of their own. Must be positive; other stores ignore it.
    /// </summary>
    public long? CacheMaxBytes { get; set; }

    /// <summary>
    /// The budget in bytes, including estimated entry overhead, that each mount uses to work out which rows of an <see cref="InertiaProp.SendChangedRows"/>
    /// prop changed. Default 16 MiB; must be positive. A list that is no longer kept is sent whole.
    /// </summary>
    public long ChangedRowsMaxBytes { get; set; } = 16 * 1024 * 1024;

    /// <summary>
    /// On a partial reload, skip the <c>Share(key, factory)</c> factories whose key the request leaves out (not in
    /// <c>X-Inertia-Partial-Data</c>, or in <c>X-Inertia-Partial-Except</c>), as Laravel does, so deferred loads, polling and infinite
    /// scroll stop paying for them. Default <c>false</c>, because a skipped factory no longer runs: one that returns an
    /// <c>Always</c> prop, or that adds errors or request shares, must stay off this path (share an <c>Always</c> prop as a value).
    /// </summary>
    public bool SkipUnrequestedSharedFactories { get; set; }
}
