using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Http;

namespace Inertia.Net;

/// <summary>Renders the HTML document of the first (non-Inertia) visit.</summary>
public interface IInertiaRootView
{
    /// <summary>Writes the HTML response. Status code and content type are already set.</summary>
    ValueTask RenderAsync(InertiaRootViewContext context);
}

/// <summary>What a root view needs to render the page.</summary>
public sealed class InertiaRootViewContext
{
    internal static readonly Dictionary<string, object?> EmptyViewData = [];

    internal InertiaRootViewContext(HttpContext httpContext, string component, string rootView, IReadOnlyDictionary<string, object?> viewData, ReadOnlyMemory<byte> pageJson, string rootElementId, SsrMode? ssrMode = null, string? cspNonce = null, SsrCaching? ssrCache = null)
    {
        SsrMode = ssrMode;
        CspNonce = cspNonce;
        SsrCache = ssrCache;
        HttpContext = httpContext;
        Component = component;
        RootView = rootView;
        ViewData = viewData;
        PageJson = pageJson;
        RootElementId = rootElementId;
    }

    /// <summary>The current request.</summary>
    public HttpContext HttpContext { get; }

    /// <summary>The page component.</summary>
    public string Component { get; }

    /// <summary>The root view name (<see cref="InertiaOptions.RootView"/> or the per-result override).</summary>
    public string RootView { get; }

    /// <summary>Data passed with <see cref="InertiaResult.WithViewData"/>.</summary>
    public IReadOnlyDictionary<string, object?> ViewData { get; }

    /// <summary>The UTF-8 page JSON, already escaped so it can be embedded in a <c>&lt;script&gt;</c> element. Only valid during <see cref="IInertiaRootView.RenderAsync"/>.</summary>
    public ReadOnlyMemory<byte> PageJson { get; }

    /// <summary>The root element id.</summary>
    public string RootElementId { get; }

    /// <summary>The SSR mode the response asked for with <see cref="InertiaResult.WithSsr"/>; null to follow the configuration.</summary>
    public SsrMode? SsrMode { get; }

    /// <summary>The request's CSP nonce (<see cref="InertiaOptions.CspNonce"/>), already checked; null when there is none.</summary>
    public string? CspNonce { get; }

    /// <summary>The SSR cache settings the response asked for with <see cref="InertiaResult.WithSsrCache(TimeSpan)"/>; null to follow the configuration.</summary>
    internal SsrCaching? SsrCache { get; }

    /// <summary>
    /// Writes <c>&lt;script data-page="{id}" type="application/json"&gt;{page}&lt;/script&gt;&lt;div id="{id}"&gt;&lt;/div&gt;</c>, with
    /// <c>nonce="..."</c> on the script when <see cref="CspNonce"/> is set.
    /// </summary>
    public void WriteBody(IBufferWriter<byte> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var id = WriteBodyStart(writer);
        writer.Write(PageJson.Span);
        WriteBodyEnd(writer, id);
    }

    internal RootElementMarkup WriteBodyStart(IBufferWriter<byte> writer)
    {
        var markup = RootElementMarkup.For(RootElementId);
        if (CspNonce is { } nonce)
        {
            writer.Write(markup.ScriptStart);
            writer.Write(" nonce=\""u8);
            Write(writer, nonce);
            writer.Write("\" type=\"application/json\">"u8);
        }
        else
        {
            writer.Write(markup.Script);
        }

        return markup;
    }

    internal static void WriteBodyEnd(IBufferWriter<byte> writer, RootElementMarkup markup) => writer.Write(markup.End);

    /// <summary>Returns the same markup as <see cref="WriteBody"/> as a string.</summary>
    public string GetBodyHtml()
    {
        using var buffer = new PooledBufferWriter(PageJson.Length + 128);
        WriteBody(buffer);
        return Encoding.UTF8.GetString(buffer.WrittenMemory.Span);
    }

    private static void Write(IBufferWriter<byte> writer, string text)
    {
        Utf8Output.Write(writer, text);
    }
}

/// <summary>The markup around the page JSON for one root element id, encoded once (the id is configuration, not request data).</summary>
internal sealed class RootElementMarkup
{
    private static volatile RootElementMarkup? s_last;

    private RootElementMarkup(string id)
    {
        Id = id;
        var encoded = HtmlEncoder.Default.Encode(id);
        ScriptStart = Encoding.UTF8.GetBytes($"<script data-page=\"{encoded}\"");
        Script = Encoding.UTF8.GetBytes($"<script data-page=\"{encoded}\" type=\"application/json\">");
        End = Encoding.UTF8.GetBytes($"</script><div id=\"{encoded}\"></div>");
    }

    public string Id { get; }

    /// <summary><c>&lt;script data-page="{id}"</c>, before a nonce attribute.</summary>
    public byte[] ScriptStart { get; }

    /// <summary>The whole opening script tag without a nonce.</summary>
    public byte[] Script { get; }

    /// <summary><c>&lt;/script&gt;&lt;div id="{id}"&gt;&lt;/div&gt;</c>.</summary>
    public byte[] End { get; }

    private const int MaxIds = 16;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, RootElementMarkup> ById = new(StringComparer.Ordinal);

    // Apps use one id, or one per mount: the last one used is checked first.
    public static RootElementMarkup For(string id)
    {
        var last = s_last;
        if (last is not null && string.Equals(last.Id, id, StringComparison.Ordinal)) return last;
        if (!ById.TryGetValue(id, out var markup))
        {
            markup = new RootElementMarkup(id);
            if (ById.Count < MaxIds) ById.TryAdd(id, markup);
        }

        return s_last = markup;
    }
}
