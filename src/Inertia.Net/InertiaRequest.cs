using System.Buffers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Inertia.Net;

/// <summary>Inertia protocol header names.</summary>
public static class InertiaHeaders
{
    /// <summary><c>X-Inertia</c>: marks an Inertia request and a JSON page response.</summary>
    public const string Inertia = "X-Inertia";

    /// <summary><c>X-Inertia-Version</c>: the client's asset version.</summary>
    public const string Version = "X-Inertia-Version";

    /// <summary><c>X-Inertia-Location</c>: target of a full page visit (409 response).</summary>
    public const string Location = "X-Inertia-Location";

    /// <summary><c>X-Inertia-Redirect</c>: redirect target that contains a fragment (409 response).</summary>
    public const string Redirect = "X-Inertia-Redirect";

    /// <summary><c>X-Inertia-Partial-Component</c>: the component a partial reload targets.</summary>
    public const string PartialComponent = "X-Inertia-Partial-Component";

    /// <summary><c>X-Inertia-Partial-Data</c>: prop paths to include.</summary>
    public const string PartialData = "X-Inertia-Partial-Data";

    /// <summary><c>X-Inertia-Partial-Except</c>: prop paths to exclude.</summary>
    public const string PartialExcept = "X-Inertia-Partial-Except";

    /// <summary><c>X-Inertia-Reset</c>: prop paths whose merge state is reset.</summary>
    public const string Reset = "X-Inertia-Reset";

    /// <summary><c>X-Inertia-Error-Bag</c>: the error bag the request's errors belong to.</summary>
    public const string ErrorBag = "X-Inertia-Error-Bag";

    /// <summary><c>X-Inertia-Except-Once-Props</c>: once keys the client already holds.</summary>
    public const string ExceptOnceProps = "X-Inertia-Except-Once-Props";

    /// <summary><c>X-Inertia-Infinite-Scroll-Merge-Intent</c>: <c>append</c> or <c>prepend</c>.</summary>
    public const string InfiniteScrollMergeIntent = "X-Inertia-Infinite-Scroll-Merge-Intent";

    /// <summary><c>Purpose</c>: <c>prefetch</c> for prefetch requests.</summary>
    public const string Purpose = "Purpose";

    /// <summary>
    /// <c>X-Socket-Id</c>: the id of the client's live-props connection, sent so a broadcast can skip the client that caused it.
    /// Client-supplied and untrusted.
    /// </summary>
    public const string SocketId = "X-Socket-Id";

    /// <summary><c>X-XSRF-TOKEN</c>: the antiforgery token the client copies from the <c>XSRF-TOKEN</c> cookie.</summary>
    public const string XsrfToken = "X-XSRF-TOKEN";

    /// <summary>
    /// <c>X-Inertia-Held-Props</c>: sent by the <c>inertia-props.ts</c> helper with the fingerprints of the <see cref="InertiaProp.SkipUnchanged"/>
    /// values it holds (<c>name=tag,name=tag</c>, or <c>none</c>).
    /// </summary>
    public const string HeldProps = "X-Inertia-Held-Props";

    /// <summary>
    /// <c>X-Inertia-Prop-Tags</c>: the fingerprints of the response's <see cref="InertiaProp.SkipUnchanged"/> props (<c>name=tag</c>). A named
    /// prop that is missing from the page is the value the client holds; <c>name=tag:base</c> marks one sent as changes to the value tagged <c>base</c>.
    /// </summary>
    public const string PropTags = "X-Inertia-Prop-Tags";

    // The request headers that select a rendered page's status, props or metadata. A shared cache must key a page on all of them:
    // a full and a partial visit to the same URL (or a current and a stale asset version) get different responses.
    internal static readonly string[] PageVaryHeaders =
        [Inertia, Version, PartialComponent, PartialData, PartialExcept, Reset, ExceptOnceProps, ErrorBag, InfiniteScrollMergeIntent, Purpose];

    internal static readonly string PageVary = string.Join(", ", PageVaryHeaders);

    /// <summary>Adds <c>X-Inertia</c> to <c>Vary</c> unless it (or <c>*</c>) is already listed.</summary>
    internal static void AppendVary(IHeaderDictionary headers, string token = Inertia)
    {
        var vary = headers.Vary;
        // A cache hit restores the page writer's list as a different string.
        if (token == Inertia && vary.Count == 1 && vary[0] == PageVary) return;
        vary = CleanVary(headers, vary);
        if (!Lists(vary, token) && !Lists(vary, "*"))
        {
            headers.Vary = StringValues.Concat(vary, token);
        }
    }

    /// <summary>
    /// Adds every request header that selects a page's content (<c>X-Inertia</c>, the version, partial reload, reset, once,
    /// error bag, merge intent and prefetch headers) to <c>Vary</c>, skipping those already listed (case-insensitive) and all of them after <c>*</c>.
    /// </summary>
    internal static void AppendPageVary(IHeaderDictionary headers)
    {
        var vary = CleanVary(headers, headers.Vary);
        if (vary.Count == 0)
        {
            headers.Vary = PageVary;
            return;
        }

        if (vary.Count == 1 && string.Equals(vary[0], PageVary, StringComparison.OrdinalIgnoreCase)) return;

        // Track the listed headers without splitting the fields again for each protocol header.
        // Both scratch buffers are bounded by the fixed protocol header list.
        Span<bool> present = stackalloc bool[PageVaryHeaders.Length];
        present.Clear();
        var count = 0;
        foreach (var value in vary)
        {
            var span = value.AsSpan();
            foreach (var range in span.Split(','))
            {
                var token = span[range].Trim();
                if (token.SequenceEqual("*")) return;
                for (var i = 0; i < PageVaryHeaders.Length; i++)
                {
                    if (present[i] || !token.Equals(PageVaryHeaders[i], StringComparison.OrdinalIgnoreCase)) continue;
                    present[i] = true;
                    if (++count == PageVaryHeaders.Length) return;
                    break;
                }
            }
        }

        if (count == 0)
        {
            headers.Vary = StringValues.Concat(vary, PageVary);
            return;
        }

        Span<char> missing = stackalloc char[PageVary.Length];
        var length = 0;
        for (var i = 0; i < present.Length; i++)
        {
            if (present[i]) continue;
            if (length > 0)
            {
                missing[length++] = ',';
                missing[length++] = ' ';
            }

            PageVaryHeaders[i].CopyTo(missing[length..]);
            length += PageVaryHeaders[i].Length;
        }

        headers.Vary = StringValues.Concat(vary, new string(missing[..length]));
    }

    private static StringValues CleanVary(IHeaderDictionary headers, StringValues vary)
    {
        // Leave well-formed existing header formatting alone; drop empty field values/tokens when present.
        foreach (var value in vary)
        {
            if (value == PageVary) continue;
            foreach (var range in value.AsSpan().Split(','))
            {
                if (!value.AsSpan()[range].Trim().IsEmpty) continue;
                var tokens = vary.SelectMany(item => (item ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                headers.Vary = new StringValues(tokens);
                return headers.Vary;
            }
        }
        return vary;
    }

    private static bool Lists(StringValues vary, string token)
    {
        foreach (var value in vary)
        {
            var span = value.AsSpan();
            foreach (var range in span.Split(','))
            {
                if (span[range].Trim().Equals(token, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }
}

/// <summary>The Inertia request headers, parsed once. Missing or empty headers are null.</summary>
public readonly struct InertiaRequest
{
    /// <summary>Parses the Inertia headers.</summary>
    public InertiaRequest(IHeaderDictionary headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        IsInertia = !StringValues.IsNullOrEmpty(headers[InertiaHeaders.Inertia]);
        Version = NullIfEmpty(headers[InertiaHeaders.Version]);
        PartialComponent = NullIfEmpty(headers[InertiaHeaders.PartialComponent]);
        // An oversized allowlist matches nothing: treating it as absent would resolve every prop, optional and deferred ones included.
        Only = ParseList(headers[InertiaHeaders.PartialData], allowlist: true);
        Except = ParseList(headers[InertiaHeaders.PartialExcept]);
        Reset = ParseList(headers[InertiaHeaders.Reset]);
        ErrorBag = NullIfEmpty(headers[InertiaHeaders.ErrorBag]);
        ExceptOnceProps = ParseList(headers[InertiaHeaders.ExceptOnceProps]);
        MergeIntentPrepend = string.Equals(headers[InertiaHeaders.InfiniteScrollMergeIntent], "prepend", StringComparison.Ordinal);
        IsPrefetch = string.Equals(headers[InertiaHeaders.Purpose], "prefetch", StringComparison.OrdinalIgnoreCase);
        IsPrecognition = string.Equals(headers[InertiaPrecognition.Header], "true", StringComparison.OrdinalIgnoreCase);
        SocketId = SocketIdOrNull(headers[InertiaHeaders.SocketId]);
    }

    /// <summary>The request carries <c>X-Inertia</c>.</summary>
    public bool IsInertia { get; }

    /// <summary>The client's asset version.</summary>
    public string? Version { get; }

    /// <summary>The component a partial reload targets.</summary>
    public string? PartialComponent { get; }

    /// <summary>Paths to include on a partial reload (null = no filter).</summary>
    public string[]? Only { get; }

    /// <summary>Paths to exclude on a partial reload (null = no filter).</summary>
    public string[]? Except { get; }

    /// <summary>Paths whose merge state is reset.</summary>
    public string[]? Reset { get; }

    /// <summary>The error bag name.</summary>
    public string? ErrorBag { get; }

    /// <summary>Once keys the client already holds.</summary>
    public string[]? ExceptOnceProps { get; }

    /// <summary>The infinite-scroll merge intent is <c>prepend</c>.</summary>
    public bool MergeIntentPrepend { get; }

    /// <summary>The request is a prefetch (<c>Purpose: prefetch</c>).</summary>
    public bool IsPrefetch { get; }

    /// <summary>The request asks for Precognition validation (<c>Precognition: true</c>).</summary>
    public bool IsPrecognition { get; }

    /// <summary>
    /// The client's live-props connection id (<c>X-Socket-Id</c>), trimmed; null when absent, blank, longer than 64 characters,
    /// or containing a character other than an ASCII letter, digit, <c>-</c>, <c>_</c>, <c>.</c> or <c>:</c>.
    /// Client-supplied: use it only to leave that connection out of a broadcast (<see cref="IInertiaLive"/>'s <c>exceptSocketId</c>),
    /// never to identify a user.
    /// </summary>
    public string? SocketId { get; }

    // Transport ids (SignalR, SSE, Pusher-style "123.456") are short and plain: anything else is ignored.
    internal const int MaxSocketIdLength = 64;
    private static readonly SearchValues<char> SocketIdCharacters =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_.:");

    private static string? SocketIdOrNull(StringValues values)
    {
        string? value = values;
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.AsSpan().Trim();
        if (trimmed.Length > MaxSocketIdLength || trimmed.ContainsAnyExcept(SocketIdCharacters))
        {
            return null;
        }

        return trimmed.Length == value.Length ? value : trimmed.ToString();
    }

    private static string? NullIfEmpty(StringValues values)
    {
        string? value = values;
        return string.IsNullOrEmpty(value) ? null : value;
    }

    // Matching costs paths x filters, so a longer list (no client sends one) is ignored as if absent (Only: as an empty allowlist).
    internal const int MaxListEntries = 256;

    // Two passes (count, then copy) so the result is allocated once at its exact size.
    private static string[]? ParseList(StringValues values, bool allowlist = false)
    {
        if (values.Count == 1 && values[0] is { Length: > 0 } value)
        {
            var comma = value.AsSpan().IndexOf(',');
            if (comma < 0)
            {
                var token = value.AsSpan().Trim();
                return token.IsEmpty ? null : [token.Length == value.Length ? value : token.ToString()];
            }

            var countWithHead = value.AsSpan(0, comma).Trim().IsEmpty ? 0 : 1;
            countWithHead = CopyTokens(value.AsSpan(comma + 1), null, countWithHead);
            if (countWithHead == 0) return null;
            if (countWithHead > MaxListEntries) return allowlist ? [] : null;
            var tokens = new string[countWithHead];
            CopyTokens(value, tokens, 0);
            return tokens;
        }

        var count = ParseList(values, null);
        if (count == 0)
        {
            return null;
        }

        if (count > MaxListEntries)
        {
            return allowlist ? [] : null;
        }

        var list = new string[count];
        ParseList(values, list);
        return list;
    }

    // Counts the non-empty trimmed entries, copying them into target when given.
    private static int ParseList(StringValues values, string[]? target)
    {
        var count = 0;
        foreach (var value in values)
        {
            count = CopyTokens(value.AsSpan(), target, count);
        }

        return count;
    }

    private static int CopyTokens(ReadOnlySpan<char> span, string[]? target, int count)
    {
        foreach (var range in span.Split(','))
        {
            var part = span[range].Trim();
            if (!part.IsEmpty)
            {
                if (target is not null) target[count] = part.ToString();
                count++;
            }
        }

        return count;
    }
}
