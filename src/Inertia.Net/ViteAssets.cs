using System.Buffers;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Inertia.Net;

/// <summary>
/// Renders the Vite tags for the entry points: the manifest-driven tags in production, or the dev server tags
/// while the Vite dev server runs (hot file present, or <see cref="ViteOptions.DevServerUrl"/> set).
/// The manifest is parsed once and the production tags are cached; in Development both reload when the file changes.
/// </summary>
public sealed class ViteAssets
{
    // At least this many tag sets are cached; a manifest with more chunks gets room for each of them as a page module.
    private const int MinCachedTagSets = 256;
    private const int MaxPageImportReferences = 256;
    private static readonly SearchValues<char> InvalidOriginCharacters = SearchValues.Create("'\"<>\\ ");

    // Mark where a nonce attribute and the request path base (HTML- or JSON-encoded) go in a cached tag set. Never produced by the
    // encoded URLs around them.
    internal const char NonceMarker = '\u0001';
    internal const char HtmlPathBaseMarker = '\u0002';
    internal const char JsonPathBaseMarker = '\u0003';

    private readonly ViteOptions _options;
    private readonly Func<HttpContext, string?>? _nonce;
    private readonly string _contentRoot;
    private readonly bool _development;
    private readonly FileCache<ManifestState> _manifests;
    private readonly FileCache<string> _hotFiles;
    private readonly FileCache<string> _manifestHashes;
    private readonly string[] _manifestCandidates;
    private string? _hash;
    private readonly HashSet<string>? _prefetchEntries;

    /// <summary>Creates the service; registered as a singleton by <c>AddInertia</c>.</summary>
    public ViteAssets(IOptions<InertiaOptions> options, IHostEnvironment environment, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _options = options.Value.Vite;
        _prefetchEntries = _options.PrefetchEntries?.ToHashSet(StringComparer.Ordinal);
        _nonce = options.Value.CspNonce;
        _contentRoot = environment.ContentRootPath;
        _development = environment.IsDevelopment();
        _manifests = new FileCache<ManifestState>(ManifestState.Load, _development, timeProvider);
        _hotFiles = new FileCache<string>(ReadHotFile, _development, timeProvider);
        _manifestHashes = new FileCache<string>(HashFile, _development, timeProvider);
        var buildRoot = Path.Combine(_contentRoot, _options.PublicDirectory, _options.BuildDirectory);
        _manifestCandidates = _options.ManifestPath is { } custom
            ? [Path.Combine(_contentRoot, custom)]
            : [Path.Combine(buildRoot, ".vite", "manifest.json"), Path.Combine(buildRoot, "manifest.json")];
    }

    /// <summary>True while the Vite dev server is considered running: <see cref="ViteOptions.DevServerUrl"/> is set, or (in Development only) the hot file exists.</summary>
    public bool IsDevServerRunning => DevOrigin() is not null;

    internal string? DevServerOrigin => DevOrigin();

    internal string HotFile => Path.Combine(_contentRoot, _options.HotFilePath ?? Path.Combine(_options.PublicDirectory, "hot"));

    /// <summary>Renders the tags for the entry points, e.g. <c>"src/app.tsx"</c> (the manifest key, relative to the Vite root).</summary>
    /// <exception cref="InvalidOperationException">An entry is not in the manifest, or there is no manifest and no dev server.</exception>
    public string RenderTags(HttpContext context, params string[] entries) => Encoding.UTF8.GetString(RenderTagsUtf8(context, entries));

    /// <summary>The React Fast Refresh preamble while the dev server runs; empty otherwise. Must come before the entry scripts.</summary>
    public string RenderReactRefresh(HttpContext context) => Encoding.UTF8.GetString(RenderReactRefreshUtf8(context));

    internal byte[] RenderTagsUtf8(HttpContext context, string[] entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return RenderTagsUtf8(context, entries, string.Join('\n', entries));
    }

    /// <summary>The tags for <paramref name="entries"/>, given their cache key: the entries joined by <c>'\n'</c>.</summary>
    internal byte[] RenderTagsUtf8(HttpContext context, string[] entries, string key, string? component = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var nonce = CspNonce.Resolve(_nonce, context);
        return RenderTagSet(context, entries, key, component, nonce).With(nonce, context.Request.PathBase.ToUriComponent());
    }

    /// <summary>The request's CSP nonce from <see cref="InertiaOptions.CspNonce"/>, checked; null when there is none.</summary>
    internal string? ResolveNonce(HttpContext context) => CspNonce.Resolve(_nonce, context);

    /// <summary>
    /// The tags for <paramref name="entries"/> as a <see cref="TagSet"/> to write with <paramref name="nonce"/>, the request's nonce
    /// already resolved (<see cref="ResolveNonce"/>), so it is not resolved again and no per-request copy of the tags is made.
    /// </summary>
    internal TagSet RenderTagSet(HttpContext context, string[] entries, string key, string? component, string? nonce)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Length == 0)
        {
            throw new ArgumentException("At least one Vite entry is required.", nameof(entries));
        }

        if (DevOrigin() is { } origin)
        {
            return TagSet.Plain(Encoding.UTF8.GetBytes(RenderDev(origin, entries, CspNonce.Attribute(nonce))));
        }

        var manifest = LoadManifest();
        var pageModule = component is null ? null : _options.PageModule?.Invoke(component);
        if (pageModule is not null && !manifest.Chunks.ContainsKey(pageModule)) pageModule = null;
        // The tags are cached with a placeholder for the request path base, so path bases (and their casing) share one set.
        // A fixed AssetBaseUrl makes the tags independent of the request path base.
        var prefetchPage = _options.Prefetch != VitePrefetch.None && _options.PrefetchEntriesForPage is not null ? component : null;
        var cacheKey = (key, pageModule, prefetchPage);
        if (!manifest.Rendered.TryGetValue(cacheKey, out var tags))
        {
            var prefix = _options.AssetBaseUrl?.TrimEnd('/') ?? $"/{_options.BuildDirectory.Trim('/')}";
            tags = TagSet.Create(RenderProduction(manifest, entries, prefix, _options.AssetBaseUrl is null, pageModule, prefetchPage), NonceMarker);
            // Never stop caching: an unexpected number of keys starts the cache over.
            if (manifest.Rendered.Count >= Math.Max(MinCachedTagSets, manifest.Chunks.Count * 2)) manifest.Rendered.Clear();
            manifest.Rendered[cacheKey] = tags;
        }

        return tags;
    }

    internal int CachedTagSets => LoadManifest().Rendered.Count;

    internal byte[] RenderReactRefreshUtf8(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return DevOrigin() is null ? [] : RenderReactRefreshUtf8(context, CspNonce.Resolve(_nonce, context));
    }

    /// <summary>The React Fast Refresh preamble with the request's already resolved <paramref name="nonce"/>.</summary>
    internal byte[] RenderReactRefreshUtf8(HttpContext context, string? nonce)
    {
        ArgumentNullException.ThrowIfNull(context);
        return DevOrigin() is { } origin
            ? Encoding.UTF8.GetBytes($"<script type=\"module\"{CspNonce.Attribute(nonce)}>import RefreshRuntime from '{origin}/@react-refresh';RefreshRuntime.injectIntoGlobalHook(window);window.$RefreshReg$ = () => {{}};window.$RefreshSig$ = () => (type) => type;window.__vite_plugin_react_preamble_installed__ = true;</script>\n")
            : [];
    }

    private static string RenderDev(string origin, string[] entries, string nonce)
    {
        var encodedOrigin = HtmlEncoder.Default.Encode(origin);
        var html = new StringBuilder($"<script type=\"module\"{nonce} src=\"{encodedOrigin}/@vite/client\"></script>\n");
        foreach (var entry in entries)
        {
            AppendEntry(html, $"{encodedOrigin}/{HtmlEncoder.Default.Encode(entry.TrimStart('/'))}", entry, nonce);
        }

        return html.ToString();
    }

    // The tags, with a NonceMarker wherever a nonce attribute goes.
    // With pathBase, the request path base goes before the prefix: HtmlPathBaseMarker in attributes, JsonPathBaseMarker in the script.
    private string RenderProduction(ManifestState manifest, string[] entries, string prefix, bool pathBase, string? pageModule, string? prefetchPage)
    {
        var html = new StringBuilder();
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        var encodedPrefix = (pathBase ? HtmlPathBaseMarker.ToString() : "") + HtmlEncoder.Default.Encode(prefix);
        var marker = NonceMarker.ToString();
        var loaded = new List<ViteManifestChunk>();
        // With Integrity, a file's hash from the chunk that emits it (a CSS file only has one when it is its own manifest entry).
        var hashes = _options.Integrity ? manifest.Hashes : null;

        // An integrity check needs a CORS fetch, which a stylesheet link only makes with crossorigin (for a CDN AssetBaseUrl).
        string Url(string file, bool stylesheet = false) => hashes is not null && hashes.TryGetValue(file, out var hash)
            ? $"{encodedPrefix}/{HtmlEncoder.Default.Encode(file)}\" integrity=\"{HtmlEncoder.Default.Encode(hash)}{(stylesheet ? "\" crossorigin=\"anonymous" : "")}"
            : $"{encodedPrefix}/{HtmlEncoder.Default.Encode(file)}";
        foreach (var entry in entries)
        {
            if (!manifest.Chunks.ContainsKey(entry))
            {
                var available = manifest.Chunks.Where(c => c.Value.IsEntry).Select(c => c.Key).ToList();
                if (available.Count == 0)
                {
                    available = [.. manifest.Chunks.Keys];
                }

                throw new InvalidOperationException($"Vite entry '{entry}' was not found in the manifest '{manifest.Path}'. Available entries: {string.Join(", ", available)}.");
            }

            // The entry first, then its static imports recursively; the visited set guards against cycles.
            var closure = new List<ViteManifestChunk>();
            var visited = new HashSet<string>(StringComparer.Ordinal);
            void Visit(string key)
            {
                if (visited.Add(key) && manifest.Chunks.TryGetValue(key, out var chunk))
                {
                    closure.Add(chunk);
                    foreach (var import in chunk.Imports ?? [])
                    {
                        Visit(import);
                    }
                }
            }

            Visit(entry);
            loaded.AddRange(closure);
            foreach (var css in closure.SelectMany(c => c.Css ?? []))
            {
                if (emitted.Add(css))
                {
                    html.Append("<link rel=\"stylesheet\"").Append(marker).Append(" href=\"").Append(Url(css, stylesheet: true)).Append("\">\n");
                }
            }

            if (emitted.Add(closure[0].File))
            {
                AppendEntry(html, Url(closure[0].File, stylesheet: closure[0].File.EndsWith(".css", StringComparison.Ordinal)), closure[0].File, marker);
            }

            foreach (var import in closure.Skip(1))
            {
                if (!import.File.EndsWith(".css", StringComparison.Ordinal) && emitted.Add(import.File))
                {
                    html.Append("<link rel=\"modulepreload\"").Append(marker).Append(" href=\"").Append(Url(import.File)).Append("\">\n");
                }
            }
        }

        if (pageModule is not null && manifest.Chunks.TryGetValue(pageModule, out var page)
            && page is { IsDynamicEntry: true } && IsJavaScript(page.File) && !emitted.Contains(page.File)
            && ReachesPage(manifest, loaded, pageModule) && emitted.Add(page.File))
        {
            html.Append("<link rel=\"modulepreload\"").Append(marker).Append(" href=\"").Append(Url(page.File)).Append("\">\n");
            if (_options.PreloadPageImports)
            {
                foreach (var file in PageImports(manifest, page, emitted))
                    html.Append("<link rel=\"modulepreload\"").Append(marker).Append(" href=\"").Append(Url(file)).Append("\">\n");
            }
        }

        if (_options.Prefetch != VitePrefetch.None && _options.PrefetchMaxFiles > 0
            && PrefetchFiles(manifest, loaded, emitted, prefetchPage) is { Count: > 0 } files)
        {
            var concurrency = _options.Prefetch == VitePrefetch.Aggressive ? files.Count : Math.Min(files.Count, _options.PrefetchConcurrency);
            AppendPrefetch(html, [.. files.Select(file => $"{prefix}/{file}")], concurrency, marker, pathBase);
        }

        return html.ToString();
    }

    private static bool ReachesPage(ManifestState manifest, List<ViteManifestChunk> loaded, string target)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<string>(loaded.SelectMany(chunk => chunk.DynamicImports ?? []));
        while (pending.TryDequeue(out var key))
        {
            if (key == target) return true;
            if (!visited.Add(key) || !manifest.Chunks.TryGetValue(key, out var chunk)) continue;
            foreach (var next in (chunk.Imports ?? []).Concat(chunk.DynamicImports ?? [])) pending.Enqueue(next);
        }

        return false;
    }

    // Breadth first so a pathological graph cannot crowd out the page's direct imports. Already emitted files
    // (including the entry and its closure) double as the visited set. Vite still applies page CSS in its own order.
    private static IEnumerable<string> PageImports(ManifestState manifest, ViteManifestChunk page, HashSet<string> emitted)
    {
        var pending = new Queue<ViteManifestChunk>();
        pending.Enqueue(page);
        var remaining = MaxPageImportReferences;
        while (pending.TryDequeue(out var parent))
        {
            foreach (var key in parent.Imports ?? [])
            {
                if (remaining-- == 0) yield break;
                if (key is null || !manifest.Chunks.TryGetValue(key, out var chunk) || chunk is null
                    || !IsJavaScript(chunk.File) || !emitted.Add(chunk.File)) continue;
                yield return chunk.File;
                pending.Enqueue(chunk);
            }
        }
    }

    private static bool IsJavaScript(string? file) =>
        file is not null && (file.EndsWith(".js", StringComparison.Ordinal) || file.EndsWith(".mjs", StringComparison.Ordinal));

    // The chunks the loaded ones can import later (dynamic imports, then their static and dynamic imports and CSS), minus what the
    // tags already load, in breadth-first order so the nearest pages come first.
    private List<string> PrefetchFiles(ManifestState manifest, List<ViteManifestChunk> loaded, HashSet<string> emitted, string? component)
    {
        var selected = _prefetchEntries;
        if (selected is { Count: 0 }) return [];
        if (_options.PrefetchEntriesForPage is { } select)
        {
            if (component is null || select(component) is not { Length: > 0 } entries) return [];
            selected = entries.ToHashSet(StringComparer.Ordinal);
            if (_prefetchEntries is not null) selected.IntersectWith(_prefetchEntries);
            if (selected.Count == 0) return [];
        }

        var files = new List<string>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<string>(loaded.SelectMany(c => c.DynamicImports ?? []));
        if (selected is not null)
        {
            // Find selected chunks even behind an unselected dynamic import, without prefetching that parent.
            var roots = new Queue<string>();
            while (pending.TryDequeue(out var key))
            {
                if (!visited.Add(key) || !manifest.Chunks.TryGetValue(key, out var chunk)) continue;
                if (selected.Contains(key)) roots.Enqueue(key);
                foreach (var next in (chunk.Imports ?? []).Concat(chunk.DynamicImports ?? [])) pending.Enqueue(next);
            }

            pending = roots;
            visited.Clear();
        }

        while (pending.TryDequeue(out var key))
        {
            if (!visited.Add(key) || !manifest.Chunks.TryGetValue(key, out var chunk))
            {
                continue;
            }

            if (emitted.Add(chunk.File))
            {
                files.Add(chunk.File);
                if (files.Count == _options.PrefetchMaxFiles) return files;
            }

            foreach (var css in chunk.Css ?? [])
            {
                if (emitted.Add(css))
                {
                    files.Add(css);
                    if (files.Count == _options.PrefetchMaxFiles) return files;
                }
            }

            foreach (var next in (chunk.Imports ?? []).Concat(selected is null ? chunk.DynamicImports ?? [] : []))
            {
                pending.Enqueue(next);
            }
        }

        return files;
    }

    // After the load event, appends low-priority <link rel="prefetch"> elements, `concurrency` at a time: each finished or failed
    // download starts the next. The links carry the script's nonce, for policies that govern prefetches too.
    private static void AppendPrefetch(StringBuilder html, string[] urls, int concurrency, string marker, bool pathBase)
    {
        // A JSON array with the default encoder: '<', '>', '&' and quotes are escaped, so it cannot close the script element.
        var list = JsonSerializer.Serialize(urls, InertiaJsonContext.Default.StringArray);
        // Every URL starts with the prefix, so a path base goes right after each opening quote (the encoder escapes quotes in values).
        if (pathBase)
            list = list.Replace("[\"", "[\"" + JsonPathBaseMarker, StringComparison.Ordinal).Replace(",\"", ",\"" + JsonPathBaseMarker, StringComparison.Ordinal);
        html.Append("<script").Append(marker).Append(">(()=>{const n=document.currentScript?.nonce,q=").Append(list)
            .Append(";const next=()=>{if(navigator.connection?.saveData)return;const h=q.shift();if(!h)return;const l=document.createElement('link');l.rel='prefetch';l.href=h;")
            .Append("l.fetchPriority='low';if(n)l.nonce=n;l.onload=l.onerror=next;document.head.append(l)};")
            .Append("addEventListener('load',()=>setTimeout(()=>{for(let i=0;i<")
            .Append(concurrency.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Append(";i++)next()}))})()</script>\n");
    }

    private static void AppendEntry(StringBuilder html, string url, string file, string nonce) =>
        html.Append(file.EndsWith(".css", StringComparison.Ordinal)
            ? $"<link rel=\"stylesheet\"{nonce} href=\"{url}\">\n"
            : $"<script type=\"module\"{nonce} src=\"{url}\"></script>\n");

    /// <summary>The asset version derived from the manifest: the first 16 bytes (hex) of its SHA-256, or <c>""</c> when there is no manifest.</summary>
    internal string ManifestHash()
    {
        if (_hash is { } known) return known;
        for (var i = 0; i < _manifestCandidates.Length; i++)
        {
            if (_manifestHashes.Get(_manifestCandidates[i]) is { } hash)
            {
                // Outside Development a loaded manifest is never re-read. Only the first candidate is final: a missing earlier one is re-checked.
                if (!_development && i == 0) _hash = hash;
                return hash;
            }
        }

        return "";
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(stream, hash);
        return Convert.ToHexStringLower(hash[..16]);
    }

    internal void CheckPublishedFiles(string[] entries)
    {
        var manifest = LoadManifest();
        var buildRoot = Path.GetFullPath(Path.Combine(_contentRoot, _options.PublicDirectory, _options.BuildDirectory));
        foreach (var entry in entries)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Queue<string>();
            pending.Enqueue(entry);
            while (pending.TryDequeue(out var key))
            {
                if (!visited.Add(key)) continue;
                if (!manifest.Chunks.TryGetValue(key, out var chunk))
                {
                    throw new InvalidOperationException($"Vite entry '{entry}' references missing manifest key '{key}' in '{manifest.Path}'.");
                }

                CheckFile(chunk.File);
                foreach (var file in (chunk.Css ?? []).Concat(chunk.Assets ?? [])) CheckFile(file);
                foreach (var import in (chunk.Imports ?? []).Concat(chunk.DynamicImports ?? [])) pending.Enqueue(import);
            }

            void CheckFile(string file)
            {
                if (string.IsNullOrEmpty(file) || Path.IsPathRooted(file))
                {
                    throw new InvalidOperationException($"Vite entry '{entry}' references invalid asset '{file}' in '{manifest.Path}'.");
                }

                var path = Path.GetFullPath(file, buildRoot);
                var relative = Path.GetRelativePath(buildRoot, path);
                if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    || Path.IsPathRooted(relative) || !File.Exists(path))
                {
                    throw new InvalidOperationException($"Vite entry '{entry}' references missing asset '{file}' under '{buildRoot}'.");
                }
            }
        }
    }

    private ManifestState LoadManifest()
    {
        foreach (var path in _manifestCandidates)
        {
            if (_manifests.Get(path) is { } manifest)
            {
                return manifest;
            }
        }

        throw new InvalidOperationException($"Vite manifest not found. Looked in: {string.Join(", ", _manifestCandidates)}. Run the Vite build (e.g. 'npm run build'), start the dev server so the hot file exists, or set InertiaOptions.Vite.ManifestPath.");
    }

    private string? DevOrigin()
    {
        if (_options.DevServerUrl is { Length: > 0 } url)
        {
            return ValidateOrigin(url);
        }

        return _development ? _hotFiles.Get(HotFile) : null;
    }

    private static string? ReadHotFile(string path)
    {
        var text = File.ReadAllText(path).Trim();
        return text.Length == 0 ? null : ValidateOrigin(text);
    }

    // The origin is echoed into a script, so only plain http(s) URLs without quote or markup characters are accepted.
    private static string ValidateOrigin(string origin)
    {
        origin = origin.TrimEnd('/');
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || origin.AsSpan().IndexOfAny(InvalidOriginCharacters) >= 0)
        {
            throw new InvalidOperationException($"'{origin}' is not a valid Vite dev server URL. Expected something like http://localhost:5173.");
        }

        return origin;
    }

    private sealed class ManifestState
    {
        private Dictionary<string, string>? _hashes;
        public IReadOnlyDictionary<string, string> Hashes => Volatile.Read(ref _hashes) ?? InitializeHashes();

        private Dictionary<string, string> InitializeHashes()
        {
            var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var chunk in Chunks.Values.Where(static chunk => !string.IsNullOrEmpty(chunk?.Integrity)))
                hashes.TryAdd(chunk.File, chunk.Integrity!);
            return Interlocked.CompareExchange(ref _hashes, hashes, null) ?? hashes;
        }

        public required string Path { get; init; }

        public required Dictionary<string, ViteManifestChunk> Chunks { get; init; }

        public ConcurrentDictionary<(string Entries, string? PageModule, string? PrefetchPage), TagSet> Rendered { get; } = new();

        public static ManifestState Load(string path)
        {
            var chunks = ViteManifestChunk.ParseManifest(File.ReadAllBytes(path))
                ?? throw new InvalidOperationException($"Vite manifest '{path}' is empty.");
            return new ManifestState { Path = path, Chunks = chunks };
        }
    }
}

/// <summary>
/// Pre-rendered tags: the bytes without a nonce or path base, and the pieces between the places a nonce attribute or the request
/// path base goes.
/// </summary>
internal sealed class TagSet
{
    private readonly byte[] _plain;
    private readonly byte[][] _parts;
    // What goes between part i and part i + 1.
    private readonly char[] _markers;
    private readonly bool _pathBase;
    // The tags for the last path base without a nonce: an app normally has one, so they are not assembled per render.
    private Rendering? _last;

    private TagSet(byte[] plain, byte[][] parts, char[] markers)
    {
        _plain = plain;
        _parts = parts;
        _markers = markers;
        _pathBase = markers.AsSpan().ContainsAny(ViteAssets.HtmlPathBaseMarker, ViteAssets.JsonPathBaseMarker);
    }

    public static TagSet Plain(byte[] html) => new(html, [html], []);
    internal byte[][] Parts => _parts;
    internal bool InsertsNonce(int index) => _markers[index] == ViteAssets.NonceMarker;

    public void Write(IBufferWriter<byte> writer, string? nonce, string pathBase)
    {
        if (nonce is null || (_pathBase && pathBase.Length != 0))
        {
            writer.Write(With(nonce, pathBase));
            return;
        }

        writer.Write(_parts[0]);
        for (var i = 0; i < _markers.Length; i++)
        {
            if (InsertsNonce(i))
            {
                writer.Write(" nonce=\""u8);
                Encoding.ASCII.GetBytes(nonce, writer);
                writer.Write("\""u8);
            }
            writer.Write(_parts[i + 1]);
        }
    }

    public static TagSet Create(string html, char nonceMarker)
    {
        ReadOnlySpan<char> markers = [nonceMarker, ViteAssets.HtmlPathBaseMarker, ViteAssets.JsonPathBaseMarker];
        var parts = new List<byte[]>();
        var between = new List<char>();
        var plain = new StringBuilder(html.Length);
        var rest = html.AsSpan();
        int index;
        while ((index = rest.IndexOfAny(markers)) >= 0)
        {
            parts.Add(Encoding.UTF8.GetBytes(rest[..index].ToString()));
            plain.Append(rest[..index]);
            between.Add(rest[index]);
            rest = rest[(index + 1)..];
        }

        parts.Add(Encoding.UTF8.GetBytes(rest.ToString()));
        plain.Append(rest);
        return new(Encoding.UTF8.GetBytes(plain.ToString()), [.. parts], [.. between]);
    }

    /// <summary>
    /// The tags, with <c>nonce="..."</c> where it goes when <paramref name="nonce"/> (already checked) is set, and
    /// <paramref name="pathBase"/> (URI-encoded) before each asset URL.
    /// </summary>
    public byte[] With(string? nonce, string pathBase)
    {
        if (!_pathBase || pathBase.Length == 0)
        {
            if (nonce is null || _markers.Length == 0) return _plain;
            pathBase = "";
        }
        else if (nonce is null && Volatile.Read(ref _last) is { } last && string.Equals(last.PathBase, pathBase, StringComparison.Ordinal))
        {
            return last.Bytes;
        }

        var attribute = nonce is null ? [] : Encoding.ASCII.GetBytes(CspNonce.Attribute(nonce));
        byte[] html = [], json = [];
        if (pathBase.Length > 0)
        {
            html = Encoding.UTF8.GetBytes(HtmlEncoder.Default.Encode(pathBase));
            var quoted = JsonSerializer.Serialize(pathBase, InertiaJsonContext.Default.String);
            json = Encoding.UTF8.GetBytes(quoted[1..^1]);
        }

        var length = _plain.Length;
        foreach (var marker in _markers) length += Insert(marker).Length;
        var result = new byte[length];
        var written = 0;
        for (var i = 0; i < _parts.Length; i++)
        {
            if (i > 0)
            {
                var insert = Insert(_markers[i - 1]);
                insert.CopyTo(result, written);
                written += insert.Length;
            }

            _parts[i].CopyTo(result, written);
            written += _parts[i].Length;
        }

        if (nonce is null) Volatile.Write(ref _last, new Rendering(pathBase, result));
        return result;

        byte[] Insert(char marker) => marker == ViteAssets.HtmlPathBaseMarker ? html : marker == ViteAssets.JsonPathBaseMarker ? json : attribute;
    }

    private sealed record Rendering(string PathBase, byte[] Bytes);
}

/// <summary>One entry of the Vite manifest.</summary>
internal sealed class ViteManifestChunk
{
    public string File { get; set; } = "";

    public string? Src { get; set; }

    public string[]? Css { get; set; }

    public string[]? Assets { get; set; }

    public bool IsEntry { get; set; }

    public string? Name { get; set; }

    public bool IsDynamicEntry { get; set; }

    public string[]? Imports { get; set; }

    public string[]? DynamicImports { get; set; }

    public string? Integrity { get; set; }

    /// <summary>
    /// The manifest as the serializer read it (case-sensitive names, unknown members skipped, last duplicate wins, null for a JSON null),
    /// with a reader instead of serializer metadata: building that metadata cost the first page tens of millions of instructions.
    /// </summary>
    /// <exception cref="JsonException">The JSON is malformed or a member has the wrong type.</exception>
    internal static Dictionary<string, ViteManifestChunk>? ParseManifest(ReadOnlySpan<byte> json)
    {
        if (json.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) json = json[3..]; // the serializer skips a UTF-8 BOM
        var reader = new Utf8JsonReader(json);
        reader.Read();
        if (reader.TokenType == JsonTokenType.Null) return null;
        Expect(ref reader, JsonTokenType.StartObject);
        var chunks = new Dictionary<string, ViteManifestChunk>();
        while (NextMember(ref reader, out var key))
        {
            reader.Read();
            chunks[key] = reader.TokenType == JsonTokenType.Null ? null! : ReadChunk(ref reader);
        }

        if (reader.Read()) throw Unexpected(ref reader); // content after the root object
        return chunks;
    }

    private static ViteManifestChunk ReadChunk(ref Utf8JsonReader reader)
    {
        Expect(ref reader, JsonTokenType.StartObject);
        var chunk = new ViteManifestChunk();
        while (NextMember(ref reader, out var name))
        {
            reader.Read();
            switch (name)
            {
                case "file": chunk.File = ReadString(ref reader)!; break;
                case "src": chunk.Src = ReadString(ref reader); break;
                case "css": chunk.Css = ReadStrings(ref reader); break;
                case "assets": chunk.Assets = ReadStrings(ref reader); break;
                case "isEntry": chunk.IsEntry = ReadBool(ref reader); break;
                case "name": chunk.Name = ReadString(ref reader); break;
                case "isDynamicEntry": chunk.IsDynamicEntry = ReadBool(ref reader); break;
                case "imports": chunk.Imports = ReadStrings(ref reader); break;
                case "dynamicImports": chunk.DynamicImports = ReadStrings(ref reader); break;
                case "integrity": chunk.Integrity = ReadString(ref reader); break;
                default: reader.Skip(); break;
            }
        }

        return chunk;
    }

    // Moves to the next member name of the current object; false at its end.
    private static bool NextMember(ref Utf8JsonReader reader, out string name)
    {
        reader.Read();
        name = reader.TokenType == JsonTokenType.PropertyName ? reader.GetString()! : "";
        return reader.TokenType == JsonTokenType.PropertyName;
    }

    private static string? ReadString(ref Utf8JsonReader reader) => reader.TokenType switch
    {
        JsonTokenType.String => reader.GetString(),
        JsonTokenType.Null => null,
        _ => throw Unexpected(ref reader),
    };

    private static bool ReadBool(ref Utf8JsonReader reader) => reader.TokenType switch
    {
        JsonTokenType.True => true,
        JsonTokenType.False => false,
        _ => throw Unexpected(ref reader),
    };

    private static string[]? ReadStrings(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        Expect(ref reader, JsonTokenType.StartArray);
        var items = new List<string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) items.Add(ReadString(ref reader)!);
        return [.. items];
    }

    private static void Expect(ref Utf8JsonReader reader, JsonTokenType type)
    {
        if (reader.TokenType != type) throw Unexpected(ref reader);
    }

    private static JsonException Unexpected(ref Utf8JsonReader reader) =>
        new($"Unexpected {reader.TokenType} in the Vite manifest at byte {reader.TokenStartIndex}.");
}
