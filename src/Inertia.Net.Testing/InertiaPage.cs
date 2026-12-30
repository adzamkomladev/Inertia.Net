using System.Globalization;
using System.Numerics;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Inertia.Net.Testing;

/// <summary>A parsed Inertia v3 page object, from a JSON response or the initial HTML <c>&lt;script data-page&gt;</c>.</summary>
public sealed partial class InertiaPage
{
    private static readonly string[] None = [];

    private readonly string _originalJson;

    private InertiaPage(JsonObject raw, JsonObject props, string originalJson) =>
        (Raw, Props, _originalJson) = (raw, props, originalJson);

    internal int? PropJsonBytes(string name)
    {
        using var document = JsonDocument.Parse(_originalJson);
        return document.RootElement.GetProperty("props").TryGetProperty(name, out var value)
            ? System.Runtime.InteropServices.JsonMarshal.GetRawUtf8Value(value).Length
            : null;
    }

    /// <summary>The HTTP response status code, including non-success error page responses.</summary>
    public int StatusCode { get; private init; }

    /// <summary>Whether the HTTP response included the <c>Cache-Control: no-store</c> directive.</summary>
    public bool NoStore { get; private init; }

    /// <summary>The uncompressed UTF-8 bytes of the original page JSON, excluding any surrounding HTML.</summary>
    public int PageJsonBytes { get; private init; }

    /// <summary>The whole page object.</summary>
    public JsonObject Raw { get; }

    /// <summary>The page <c>props</c>.</summary>
    public JsonObject Props { get; }

    /// <summary>The page component name.</summary>
    public string Component => (string)Raw["component"]!;

    /// <summary>The page URL (path and query).</summary>
    public string Url => (string)Raw["url"]!;

    /// <summary>The asset version (<c>""</c> when absent).</summary>
    public string Version => Raw["version"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    /// <summary>Deferred prop paths by group.</summary>
    public IReadOnlyDictionary<string, string[]> DeferredProps =>
        Raw["deferredProps"] is JsonObject o ? o.ToDictionary(p => p.Key, p => Strings(p.Value)) : [];

    /// <summary>Paths of props to append-merge.</summary>
    public string[] MergeProps => Strings(Raw["mergeProps"]);

    /// <summary>Paths of props to prepend-merge.</summary>
    public string[] PrependProps => Strings(Raw["prependProps"]);

    /// <summary>Paths of props to deep-merge.</summary>
    public string[] DeepMergeProps => Strings(Raw["deepMergeProps"]);

    /// <summary>Merge match keys (<c>path.field</c>).</summary>
    public string[] MatchPropsOn => Strings(Raw["matchPropsOn"]);

    /// <summary>Paths of props whose loader failed and was rescued.</summary>
    public string[] RescuedProps => Strings(Raw["rescuedProps"]);

    /// <summary>Top-level keys that came from shared props.</summary>
    public string[] SharedProps => Strings(Raw["sharedProps"]);

    /// <summary>Infinite-scroll metadata by path (empty object when absent).</summary>
    public JsonObject ScrollProps => Raw["scrollProps"] as JsonObject ?? [];

    /// <summary>Once-prop metadata by key (empty object when absent).</summary>
    public JsonObject OnceProps => Raw["onceProps"] as JsonObject ?? [];

    /// <summary>Live-prop listeners by path (empty object when absent): <c>{"listeners":[{"channel":{"name","type"},"events":[...]}],"throttle"?}</c>.</summary>
    public JsonObject LiveProps => Raw["liveProps"] as JsonObject ?? [];

    /// <summary>Flash data (empty object when absent).</summary>
    public JsonObject Flash => Raw["flash"] as JsonObject ?? [];

    /// <summary>Whether <c>encryptHistory</c> is set.</summary>
    public bool EncryptHistory => Flag("encryptHistory");

    /// <summary>Whether <c>clearHistory</c> is set.</summary>
    public bool ClearHistory => Flag("clearHistory");

    /// <summary>Whether <c>preserveFragment</c> is set.</summary>
    public bool PreserveFragment => Flag("preserveFragment");

    /// <summary>Whether <c>preserveBigIntegers</c> is set.</summary>
    public bool PreserveBigIntegers => Flag("preserveBigIntegers");

    private bool Flag(string name) => Raw[name] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    private static string[] Strings(JsonNode? n) => n is JsonArray a ? [.. a.Select(x => x!.GetValue<string>())] : None;

    /// <summary>Returns the prop at a dot path (array indexes allowed), or null when it is missing or JSON null.</summary>
    public JsonNode? Prop(string dotPath) => Json.TryGet(Props, dotPath, out var v) ? v : null;

    /// <summary>Whether a prop exists at the dot path (JSON null counts as existing).</summary>
    public bool HasProp(string dotPath) => Json.TryGet(Props, dotPath, out _);

    /// <summary>Reads a prop as <see cref="BigInteger"/>: decodes <c>{"$bigint":"..."}</c> or a plain JSON integer.</summary>
    public BigInteger PropBigInteger(string dotPath) => Prop(dotPath) switch
    {
        JsonObject o when o["$bigint"] is JsonValue s && s.TryGetValue<string>(out var digits) => BigInteger.Parse(digits, CultureInfo.InvariantCulture),
        JsonValue v when v.GetValueKind() == JsonValueKind.Number => BigInteger.Parse(v.ToJsonString(), CultureInfo.InvariantCulture),
        var other => throw new InertiaAssertionException($"Property [{dotPath}] is not an integer or $bigint: {Json.Show(other)}."),
    };

    /// <summary>
    /// Parses an Inertia page from a JSON response (needs <c>X-Inertia: true</c>) or an HTML response
    /// containing <c>&lt;script data-page="..." type="application/json"&gt;</c>.
    /// </summary>
    public static async Task<InertiaPage> ParseAsync(HttpResponseMessage response, CancellationToken cancellationToken = default)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var snippet = body.Length > 200 ? body[..200] + "..." : body;
        var status = $"HTTP {(int)response.StatusCode} {response.StatusCode}, Content-Type: {response.Content.Headers.ContentType?.MediaType ?? "none"}";

        InertiaAssertionException Invalid(string why) =>
            new($"Not a valid Inertia response: {why} [{status}] Body: {snippet}");

        string json;
        if (response.Headers.Contains("X-Inertia")) json = body;
        else
        {
            var m = ScriptTag().Matches(body).FirstOrDefault(s => DataPageAttr().IsMatch(s.Groups[1].Value));
            if (m is null) throw Invalid("no X-Inertia response header and no <script data-page> element found.");
            json = m.Groups[2].Value;
        }

        JsonObject? raw;
        try { raw = JsonNode.Parse(json) as JsonObject; }
        catch (JsonException e) { throw Invalid($"page is not valid JSON ({e.Message})"); }

        if (raw is null) throw Invalid("page is not a JSON object.");
        if (raw["component"] is not JsonValue c || !c.TryGetValue<string>(out _)) throw Invalid("page has no string 'component'.");
        if (raw["url"] is not JsonValue u || !u.TryGetValue<string>(out _)) throw Invalid("page has no string 'url'.");
        if (raw["props"] is not JsonObject props) throw Invalid("page has no 'props' object.");
        return new InertiaPage(raw, props, json)
        {
            NoStore = response.Headers.CacheControl?.NoStore == true,
            StatusCode = (int)response.StatusCode, PageJsonBytes = Encoding.UTF8.GetByteCount(json),
            PropTags = response.Headers.TryGetValues("X-Inertia-Prop-Tags", out var tags) ? string.Join(',', tags) : null,
        };
    }

    /// <summary>
    /// Visits another page with this page's asset version and the unexpired once values it actually received.
    /// Keep using the same client to carry cookies. This is a regular visit, not a partial reload.
    /// </summary>
    public Task<HttpResponseMessage> VisitWithOncePropsAsync(HttpClient client, string url, TimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default)
    {
        var now = (timeProvider ?? TimeProvider.System).GetUtcNow().ToUnixTimeMilliseconds();
        var keys = OnceProps.Where(entry => entry.Value is JsonObject metadata
            && metadata["prop"] is JsonValue prop && prop.TryGetValue<string>(out var path) && HasProp(path)
            && (metadata["expiresAt"] is null || metadata["expiresAt"] is JsonValue expiry
                && expiry.TryGetValue<long>(out var milliseconds) && milliseconds > now))
            .Select(static entry => entry.Key);
        var retained = string.Join(',', keys);
        return client.InertiaGetAsync(url, Version, request =>
        {
            if (retained.Length != 0) request.Headers.TryAddWithoutValidation("X-Inertia-Except-Once-Props", retained);
        }, cancellationToken);
    }

    /// <summary>
    /// Issues a reload using the client's combined selectors. Verifies a successful Inertia response for the
    /// same component, URL and version. Disable automatic redirects on the client to detect intermediate redirects.
    /// Assert the desired props on the returned page; rescued and always-included props can override the selection.
    /// </summary>
    public async Task<InertiaPage> AssertReloadAsync(HttpClient client, string[]? only = null, string[]? reset = null,
        string[]? except = null, CancellationToken cancellationToken = default)
    {
        using var response = await client.InertiaGetAsync(Url, Version, r =>
        {
            if (only is { Length: > 0 } || reset is { Length: > 0 } || except is { Length: > 0 })
                r.Headers.TryAddWithoutValidation("X-Inertia-Partial-Component", Component);
            if (only is { Length: > 0 } || reset is { Length: > 0 })
                r.Headers.TryAddWithoutValidation("X-Inertia-Partial-Data", string.Join(',', (only ?? []).Concat(reset ?? [])));
            if (reset is { Length: > 0 }) r.Headers.TryAddWithoutValidation("X-Inertia-Reset", string.Join(',', reset));
            if (except is { Length: > 0 }) r.Headers.TryAddWithoutValidation("X-Inertia-Partial-Except", string.Join(',', except));
        }, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InertiaAssertionException($"Reload of [{Url}] returned HTTP {(int)response.StatusCode} {response.StatusCode}.");
        if (!response.Headers.TryGetValues("X-Inertia", out var values) || !values.SequenceEqual(["true"], StringComparer.OrdinalIgnoreCase))
            throw new InertiaAssertionException("Expected X-Inertia: true on reload.");
        var page = await ParseAsync(response, cancellationToken);
        Check("component", Component, page.Component);
        Check("url", Url, page.Url);
        Check("version", Version, page.Raw["version"] is JsonValue value && value.TryGetValue<string>(out var version) ? version : null);
        return page;

        static void Check(string field, string expected, string? actual)
        {
            if (expected != actual)
                throw new InertiaAssertionException($"Expected reload {field} [{expected}] but received [{actual ?? "missing"}].");
        }
    }

    /// <summary>Partial reload asking only for <paramref name="only"/>; asserts that those props exist in the result.</summary>
    public async Task<InertiaPage> ReloadOnlyAsync(HttpClient client, params string[] only)
    {
        var page = await ReloadAsync(client, "X-Inertia-Partial-Data", only);
        new AssertableInertia(page).HasAll(only);
        return page;
    }

    /// <summary>Loads the next page of the scroll prop with a partial reload.</summary>
    public Task<InertiaPage> LoadNextPageAsync(HttpClient client, string path) => LoadScrollPageAsync(client, path, previous: false);

    /// <summary>Loads the previous page of the scroll prop with a partial reload and prepend intent.</summary>
    public Task<InertiaPage> LoadPreviousPageAsync(HttpClient client, string path) => LoadScrollPageAsync(client, path, previous: true);

    private async Task<InertiaPage> LoadScrollPageAsync(HttpClient client, string path, bool previous)
    {
        var direction = previous ? "previous" : "next";
        if (ScrollProps[path] is not JsonObject metadata || metadata[$"{direction}Page"] is not JsonValue value)
            throw new InertiaAssertionException($"Scroll prop [{path}] has no {direction} page.");
        if (metadata["pageName"] is not JsonValue name || !name.TryGetValue<string>(out var pageName) || string.IsNullOrEmpty(pageName))
            throw new InertiaAssertionException($"Scroll prop [{path}] has no page parameter name.");
        var pageValue = value.TryGetValue<string>(out var cursor) ? cursor
            : value.GetValueKind() == JsonValueKind.Number ? value.ToJsonString()
            : throw new InertiaAssertionException($"Scroll prop [{path}] has an invalid {direction} page value.");
        var queryIndex = Url.IndexOf('?', StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(queryIndex < 0 ? "" : Url[queryIndex..]);
        query[pageName] = pageValue;
        var url = (queryIndex < 0 ? Url : Url[..queryIndex]) + QueryString.Create(query);
        using var response = await client.InertiaGetAsync(url, Version, request =>
        {
            request.Headers.TryAddWithoutValidation("X-Inertia-Partial-Component", Component);
            request.Headers.TryAddWithoutValidation("X-Inertia-Partial-Data", path);
            if (previous) request.Headers.TryAddWithoutValidation("X-Inertia-Infinite-Scroll-Merge-Intent", "prepend");
        });
        var page = await ParseAsync(response);
        new AssertableInertia(page).Has(path);
        return page;
    }

    /// <summary>Partial reload excluding <paramref name="except"/>; asserts that those props are missing in the result.</summary>
    public async Task<InertiaPage> ReloadExceptAsync(HttpClient client, params string[] except)
    {
        var page = await ReloadAsync(client, "X-Inertia-Partial-Except", except);
        new AssertableInertia(page).MissingAll(except);
        return page;
    }

    /// <summary>Loads deferred props of the given groups (all groups when none given) with a partial reload.</summary>
    public Task<InertiaPage> LoadDeferredPropsAsync(HttpClient client, params string[] groups)
    {
        var paths = DeferredProps.Where(g => groups.Length == 0 || groups.Contains(g.Key)).SelectMany(g => g.Value).ToArray();
        if (paths.Length == 0)
            throw new InertiaAssertionException($"No deferred props to load{(groups.Length > 0 ? $" in groups [{string.Join(", ", groups)}]" : "")}.");
        return ReloadAsync(client, "X-Inertia-Partial-Data", paths);
    }

    private async Task<InertiaPage> ReloadAsync(HttpClient client, string header, string[] paths, CancellationToken cancellationToken = default)
    {
        using var response = await client.InertiaGetAsync(Url, Version, r =>
        {
            r.Headers.TryAddWithoutValidation("X-Inertia-Partial-Component", Component);
            r.Headers.TryAddWithoutValidation(header, string.Join(',', paths));
        }, cancellationToken);
        return await ParseAsync(response, cancellationToken);
    }

    [GeneratedRegex(@"<script\b([^>]*)>(.*?)</script>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ScriptTag();

    [GeneratedRegex(@"(^|\s)data-page\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex DataPageAttr();
}
