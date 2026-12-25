using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Pipelines;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Inertia.Net;

/// <summary>
/// The server-side-rendered head and body of a page, as UTF-8 HTML. Supplied by the SSR phase; null means render on the client.
/// A render parsed from an SSR response lives in a pooled array: dispose it once the HTML is written.
/// </summary>
internal sealed class SsrRender : IDisposable
{
    private byte[]? _rented;

    public SsrRender(ReadOnlyMemory<byte> head, ReadOnlyMemory<byte> body)
    {
        Head = head;
        Body = body;
    }

    public SsrRender(string head, string body)
        : this(Encoding.UTF8.GetBytes(head), Encoding.UTF8.GetBytes(body))
    {
    }

    internal SsrRender(byte[] rented, Range head, Range body)
    {
        _rented = rented;
        Head = rented.AsMemory(head);
        Body = rented.AsMemory(body);
    }

    public ReadOnlyMemory<byte> Head { get; private set; }

    public ReadOnlyMemory<byte> Body { get; private set; }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _rented, null) is { } rented)
        {
            Head = Body = default;
            PooledBufferWriter.Return(rented);
        }
    }
}

/// <summary>Seam for SSR: when registered, <see cref="RootTemplateView"/> renders <c>@inertiaHead</c> and <c>@inertia</c> from the result.</summary>
internal interface IInertiaSsrRenderer
{
    /// <summary>Renders the page on the SSR server, or returns null to fall back to client-side rendering.</summary>
    ValueTask<SsrRender?> RenderAsync(InertiaRootViewContext context);
}

/// <summary>The default root view: an HTML file with <c>@inertia</c>, <c>@inertiaHead</c>, <c>@vite(...)</c>, <c>@viteReactRefresh</c> and <c>@viewData("key")</c> tokens.</summary>
internal sealed class RootTemplateView : IInertiaRootView
{
    private readonly string _contentRoot;
    private readonly ViteAssets _vite;
    private readonly IInertiaSsrRenderer? _ssr;
    private readonly FileCache<RootTemplate> _templates;
    private const int MaxCachedPaths = 256;
    private const int MaxWriteSlice = 32 * 1024;
    private readonly string _contentRootPrefix;
    private readonly ConcurrentDictionary<string, string> _paths = new(StringComparer.Ordinal); // root view name -> full path

    public RootTemplateView(IHostEnvironment environment, ViteAssets vite, TimeProvider timeProvider, IInertiaSsrRenderer? ssr = null)
    {
        _contentRoot = environment.ContentRootPath;
        _contentRootPrefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_contentRoot)) + Path.DirectorySeparatorChar;
        _vite = vite;
        _ssr = ssr;
        _templates = new FileCache<RootTemplate>(path => RootTemplate.Parse(File.ReadAllText(path), path), environment.IsDevelopment(), timeProvider);
    }

    public async ValueTask RenderAsync(InertiaRootViewContext context)
    {
        var path = ResolvePath(context.RootView);
        var template = _templates.Get(path)
            ?? throw new FileNotFoundException($"The Inertia root template '{path}' was not found. Create it (it must contain @inertia), or set InertiaOptions.RootView / InertiaResult.WithRootView.", path);

        var http = context.HttpContext;
        using var ssr = _ssr is null ? null : await _ssr.RenderAsync(context);

        // The Vite tags can fail (no manifest, unknown entry): resolve them before the first byte goes out, so a failure surfaces
        // as a clean exception instead of an error page appended to half a document.
        var vite = template.ViteCount == 0 ? null : ArrayPool<TagSet>.Shared.Rent(template.ViteCount);
        try
        {
            var v = 0;
            foreach (var segment in template.Segments)
            {
                if (segment.Kind == RootTemplate.Kind.Vite)
                {
                    vite![v++] = _vite.RenderTagSet(http, segment.Args!, segment.Key!, context.Component, context.CspNonce);
                }
            }

            await WriteAsync(context, template, ssr, vite);
        }
        finally
        {
            if (vite is not null)
            {
                Array.Clear(vite, 0, template.ViteCount);
                ArrayPool<TagSet>.Shared.Return(vite);
            }
        }

        await http.Response.BodyWriter.FlushAsync(http.RequestAborted);
    }

    private async ValueTask WriteAsync(InertiaRootViewContext context, RootTemplate template, SsrRender? ssr, TagSet[]? vite)
    {
        var http = context.HttpContext;
        var writer = http.Response.BodyWriter;
        var v = 0;
        foreach (var segment in template.Segments)
        {
            if (segment.Kind == RootTemplate.Kind.Body)
            {
                if (ssr is { } body)
                {
                    if (template.SliceableBody) await WriteSlicedAsync(writer, body.Body, http.RequestAborted);
                    else writer.Write(body.Body.Span);
                }
                else if (context.PageJson.Length > MaxWriteSlice && template.SliceableBody)
                {
                    var markup = context.WriteBodyStart(writer);
                    await WriteSlicedAsync(writer, context.PageJson, http.RequestAborted);
                    InertiaRootViewContext.WriteBodyEnd(writer, markup);
                }
                else
                {
                    context.WriteBody(writer);
                }

                continue;
            }

            WriteSegment(context, segment, ssr, vite, ref v);
        }
    }

    // A large body goes out in flushed slices, so it waits for the client instead of Kestrel holding a second full copy of the page.
    private static async ValueTask WriteSlicedAsync(PipeWriter writer, ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        if (body.Length <= MaxWriteSlice)
        {
            writer.Write(body.Span);
            return;
        }

        for (var offset = 0; offset < body.Length; offset += MaxWriteSlice)
        {
            await writer.WriteAsync(body.Slice(offset, Math.Min(MaxWriteSlice, body.Length - offset)), cancellationToken);
        }
    }

    private void WriteSegment(InertiaRootViewContext context, RootTemplate.Segment segment, SsrRender? ssr, TagSet[]? vite, ref int v)
    {
        var http = context.HttpContext;
        var writer = http.Response.BodyWriter;
        if (segment.Kind is RootTemplate.Kind.Head or RootTemplate.Kind.Vite or RootTemplate.Kind.ReactRefresh)
        {
            EarlyFetch.Take(http)?.Write(writer, context.CspNonce); // before any stylesheet, which would hold the script back
        }

        switch (segment.Kind)
        {
            case RootTemplate.Kind.Literal:
                writer.Write(segment.Bytes);
                break;
            case RootTemplate.Kind.Head:
                if (ssr is { } head)
                {
                    writer.Write(head.Head.Span);
                }
                else if (http.Features.Get<InertiaFeature>()?.HeadHtml is { } tags)
                {
                    // the client keeps them up to date
                    for (var i = 0; i < tags.Length; i++)
                    {
                        if (i > 0) writer.Write("\n"u8);
                        Utf8Output.Write(writer, tags[i]);
                    }
                }

                break;
            case RootTemplate.Kind.Vite:
                vite![v++].Write(writer, context.CspNonce, http.Request.PathBase.ToUriComponent());
                break;
            case RootTemplate.Kind.ReactRefresh:
                writer.Write(_vite.RenderReactRefreshUtf8(http, context.CspNonce));
                break;
            case RootTemplate.Kind.ViewData:
                if (context.ViewData.TryGetValue(segment.Args![0], out var value) && Convert.ToString(value, CultureInfo.InvariantCulture) is { } text)
                {
                    WriteString(writer, HtmlEncoder.Default.Encode(text));
                }

                break;
        }
    }

    // Root views are app-relative paths chosen by the app; one that escapes the content root (an absolute path, "..") is refused,
    // so a root view name that ever comes from request input cannot read arbitrary files. The name cache is bounded too.
    private string ResolvePath(string view)
    {
        if (_paths.TryGetValue(view, out var path))
        {
            return path;
        }

        path = Path.GetFullPath(Path.Combine(_contentRoot, view));
        if (!path.StartsWith(_contentRootPrefix, OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"The Inertia root view '{view}' resolves outside the content root '{_contentRoot}'. Root views are paths relative to the content root and must not come from request input.");
        }

        if (_paths.Count < MaxCachedPaths)
        {
            _paths.TryAdd(view, path);
        }

        return path;
    }

    private static void WriteString(IBufferWriter<byte> writer, string text)
    {
        Utf8Output.Write(writer, text);
    }
}

/// <summary>A parsed root template: pre-encoded literal chunks and tokens.</summary>
internal sealed class RootTemplate
{
    internal enum Kind
    {
        Literal,
        Head,
        Body,
        Vite,
        ReactRefresh,
        ViewData,
    }

    /// <summary>A template piece. A Vite segment's <c>Key</c> is its entries joined by <c>'\n'</c>: the tag cache key, built once.</summary>
    internal readonly record struct Segment(Kind Kind, byte[]? Bytes = null, string[]? Args = null, string? Key = null);

    private RootTemplate(Segment[] segments)
    {
        Segments = segments;
        ViteCount = segments.Count(s => s.Kind == Kind.Vite);
        // Once a slice is flushed the response has started; only tokens that cannot fail may follow the body then.
        var body = Array.FindIndex(segments, s => s.Kind == Kind.Body);
        SliceableBody = body >= 0 && segments.Skip(body + 1).All(s => s.Kind is Kind.Literal or Kind.Vite or Kind.Head or Kind.Body);
    }

    public Segment[] Segments { get; }

    /// <summary>The number of <c>@vite(...)</c> tokens.</summary>
    public int ViteCount { get; }

    /// <summary>Whether a large body may be written in flushed slices: no token after it can throw (<c>@viewData</c>, <c>@viteReactRefresh</c>).</summary>
    public bool SliceableBody { get; }

    /// <summary>Parses the template text (a leading BOM is already stripped by <see cref="File.ReadAllText(string)"/>).</summary>
    public static RootTemplate Parse(string text, string path)
    {
        var segments = new List<Segment>();
        var literal = new StringBuilder();
        void Add(Segment segment)
        {
            if (literal.Length > 0)
            {
                segments.Add(new Segment(Kind.Literal, Encoding.UTF8.GetBytes(literal.ToString())));
                literal.Clear();
            }

            segments.Add(segment);
        }

        for (var i = 0; i < text.Length;)
        {
            if (text[i] != '@')
            {
                literal.Append(text[i++]);
                continue;
            }

            var rest = text.AsSpan(i + 1);
            if (rest.StartsWith("@", StringComparison.Ordinal))
            {
                literal.Append('@');
                i += 2;
            }
            else if (IsToken(rest, "inertiaHead"))
            {
                Add(new Segment(Kind.Head));
                i += 1 + "inertiaHead".Length;
            }
            else if (IsToken(rest, "inertia"))
            {
                Add(new Segment(Kind.Body));
                i += 1 + "inertia".Length;
            }
            else if (IsToken(rest, "viteReactRefresh"))
            {
                Add(new Segment(Kind.ReactRefresh));
                i += 1 + "viteReactRefresh".Length;
            }
            else if (IsToken(rest, "vite") || IsToken(rest, "viewData"))
            {
                var vite = IsToken(rest, "vite");
                var name = vite ? "vite" : "viewData";
                var start = i;
                i += 1 + name.Length;
                var args = ParseArguments(text, ref i)
                    ?? throw new InvalidOperationException($"Invalid @{name} in '{path}' at line {Line(text, start)}. Expected @{name}(\"...\"){(vite ? " with one or more comma-separated entries" : " with a single key")}.");
                if (args.Length == 0 || (!vite && args.Length != 1))
                {
                    throw new InvalidOperationException($"Invalid @{name} in '{path}' at line {Line(text, start)}: wrong number of arguments.");
                }

                Add(new Segment(vite ? Kind.Vite : Kind.ViewData, Args: args, Key: vite ? string.Join('\n', args) : null));
            }
            else
            {
                literal.Append(text[i++]); // CSS at-rules, e-mail addresses, ...
            }
        }

        if (literal.Length > 0)
        {
            segments.Add(new Segment(Kind.Literal, Encoding.UTF8.GetBytes(literal.ToString())));
        }

        if (!segments.Exists(s => s.Kind == Kind.Body))
        {
            throw new InvalidOperationException($"The Inertia root template '{path}' has no @inertia token. Add @inertia where the page should be rendered, inside <body>.");
        }

        return new RootTemplate([.. segments]);
    }

    private static bool IsToken(ReadOnlySpan<char> rest, string name) =>
        rest.StartsWith(name, StringComparison.Ordinal) && (rest.Length == name.Length || !(char.IsLetterOrDigit(rest[name.Length]) || rest[name.Length] == '_'));

    private static int Line(string text, int index) => 1 + text.AsSpan(0, index).Count('\n');

    /// <summary>Parses <c>("a", 'b')</c> at <paramref name="i"/>; returns null when malformed.</summary>
    private static string[]? ParseArguments(string text, ref int i)
    {
        var args = new List<string>();
        if (i >= text.Length || text[i] != '(')
        {
            return null;
        }

        i++;
        while (true)
        {
            SkipWhitespace(text, ref i);
            if (i >= text.Length || (text[i] != '"' && text[i] != '\''))
            {
                return null;
            }

            var quote = text[i++];
            var end = text.IndexOf(quote, i);
            if (end < 0 || text.AsSpan(i, end - i).ContainsAny('\r', '\n'))
            {
                return null;
            }

            args.Add(text[i..end]);
            i = end + 1;
            SkipWhitespace(text, ref i);
            if (i >= text.Length)
            {
                return null;
            }

            if (text[i++] == ')')
            {
                return [.. args];
            }

            if (text[i - 1] != ',')
            {
                return null;
            }
        }
    }

    private static void SkipWhitespace(string text, ref int i)
    {
        while (i < text.Length && char.IsWhiteSpace(text[i]))
        {
            i++;
        }
    }
}
