using System.Collections.Concurrent;
using Microsoft.AspNetCore.HttpOverrides;

// `Inertia.Net.Docs --healthcheck`: the container health check. The chiseled image has no shell or curl,
// so the app asks its own running instance for /health and exits 0 or 1 without starting a host.
if (args is ["--healthcheck"])
{
    var port = Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS")?.Split(';', ',')[0] ?? "8080";
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
    try
    {
        using var response = await http.GetAsync(new Uri($"http://127.0.0.1:{port}/health"));
        return response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
    {
        return 1;
    }
}

// Embedded SSR (QuickJS, ssr/embedded.js) is enabled by default; set INERTIA_SSR=0 for client-only rendering.
var ssr = Environment.GetEnvironmentVariable("INERTIA_SSR") != "0";
var development = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") == "Development";

var builder = WebApplication.CreateBuilder(args);

// Coolify's Traefik proxy terminates TLS. Trust its forwarded scheme so cookies are Secure and
// Inertia's absolute 409 locations use https. Do not publish the container port directly.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.ForwardLimit = 1;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

builder.Services.AddResponseCompression();
builder.Services.AddAntiforgery(o => o.HeaderName = InertiaHeaders.XsrfToken);
builder.Services.AddInertia(o =>
{
    o.Share("appName", "Inertia.Net");
    o.Share("version", typeof(InertiaHeaders).Assembly.GetName().Version!.ToString(3));
    // Prefetch the article shell without eagerly downloading every section and the search index.
    o.Vite.Prefetch = VitePrefetch.Waterfall;
    o.Vite.PrefetchEntries = ["ClientApp/pages/Docs/Show.tsx"];
    o.Pages.Directory = "ClientApp/pages";
    o.TypeScript.RoutesOutputPath = "ClientApp/types/routes.ts"; // written in Development, or with --inertia-types
    if (ssr)
    {
        // Rendered inside this process: no Node or Bun at run time. Every page is the same for every visitor, so each render
        // is cached for 10 days and served stale for 2 more while it is rendered again; one worker is enough.
        o.Ssr.UseQuickJs(q => q.Workers = 1);
        o.Ssr.Cache.Duration = TimeSpan.FromDays(10);
        o.Ssr.Cache.StaleFor = TimeSpan.FromDays(2);
        // Every page is rendered once at startup, so no visitor waits for a render after a deploy.
        o.Ssr.Cache.PrewarmPaths.Add("/");
        foreach (var slug in DocsCatalog.All(builder.Environment).Keys)
        {
            o.Ssr.Cache.PrewarmPaths.Add($"/docs/{slug}");
        }
    }
});
if (development)
{
    builder.Services.AddInertiaDevTools();
}

if (builder.Configuration["SiteUrl"] is { Length: > 0 } siteUrl)
{
    Seo.SiteUrl = siteUrl.TrimEnd('/');
}

var app = builder.Build();

app.UseForwardedHeaders();
app.UseResponseCompression();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = c =>
    {
        if (c.Context.Request.Path.StartsWithSegments("/build/assets"))
        {
            c.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        }
    },
});
app.UseInertia();
app.UseInertiaAntiforgery();

if (development)
{
    app.MapInertiaDevTools();
}

app.MapGet("/", (HttpContext http) => Render("Home").WithHead(Seo.Tags(http,
    "Inertia.Net — React, Vue and Svelte for ASP.NET Core",
    "Inertia.Net lets .NET developers build React, Vue and Svelte frontends on ASP.NET Core without writing a separate API.")))
    .WithName("home");
app.MapGet("/health", () => Results.Text("ok"));
app.MapMethods("/docs", ["GET", "HEAD"], () => Results.Redirect("/docs/introduction"));
// The 1.12.0 package READMEs link the page under its first name.
app.MapMethods("/docs/ssr-quickjs", ["GET", "HEAD"], () => Results.Redirect("/docs/embedded-ssr", permanent: true));
app.MapGet("/docs/{**slug}", (string slug, HttpContext http, IWebHostEnvironment environment) =>
    DocsCatalog.Find(environment, slug) is { } doc
        ? Render("Docs/Show", new InertiaProps { ["slug"] = slug })
            .WithHead(Seo.Tags(http, $"{doc.Title} — Inertia.Net Docs", doc.Description ?? $"Inertia.Net documentation: {doc.Title}", doc.Section))
        : NotFound(http)).WithName("docs.show");
app.MapFallback(NotFound);

await app.RunAsync();
return 0;

static IResult NotFound(HttpContext http) => Render("NotFound").WithStatusCode(404).WithHead(Seo.Tags(http,
    "Page not found — Inertia.Net", "The requested page is not part of the Inertia.Net documentation.", noIndex: true));

/// <summary>A documentation page's front matter.</summary>
internal sealed record DocInfo(string Title, string? Description, string? Section);

/// <summary>The documentation pages that exist, read from <c>content/docs</c>, with their front matter.</summary>
internal static class DocsCatalog
{
    private static readonly ConcurrentDictionary<string, Dictionary<string, DocInfo>> Cache = new(StringComparer.Ordinal);

    public static DocInfo? Find(IWebHostEnvironment environment, string slug) => All(environment).GetValueOrDefault(slug.Trim('/'));

    /// <summary>Every page by slug.</summary>
    public static Dictionary<string, DocInfo> All(IWebHostEnvironment environment) =>
        Cache.GetOrAdd(Path.Combine(environment.ContentRootPath, "content", "docs"), static path => !Directory.Exists(path)
            ? new Dictionary<string, DocInfo>(StringComparer.Ordinal)
            : Directory.EnumerateFiles(path, "*.mdx", SearchOption.AllDirectories).ToDictionary(
                file => Path.GetRelativePath(path, file).Replace('\\', '/')[..^4], Read, StringComparer.Ordinal));

    // The "key: value" lines between the leading "---" fences; values are plain text in this site's pages.
    private static DocInfo Read(string file)
    {
        var fields = File.ReadLines(file).Skip(1).TakeWhile(line => line != "---")
            .Select(line => line.Split(':', 2)).Where(parts => parts.Length == 2)
            .ToDictionary(parts => parts[0].Trim(), parts => parts[1].Trim().Trim('"'), StringComparer.Ordinal);
        return new DocInfo(fields.GetValueOrDefault("title") ?? Path.GetFileNameWithoutExtension(file), fields.GetValueOrDefault("description"), fields.GetValueOrDefault("section"));
    }
}

/// <summary>The page's title, description, canonical URL, Open Graph and Twitter tags, set on the server (<c>serverHead</c>).</summary>
internal static class Seo
{
    /// <summary>
    /// The site's public origin (configuration <c>SiteUrl</c>). Not the request's host: the head is part of the page JSON, which keys
    /// the SSR cache, so a host-dependent head would make prewarmed renders (requested on the listen address) miss for visitors.
    /// </summary>
    public static string SiteUrl { get; set; } = "https://inertia-dotnet.temtem.dev";

    public static Action<InertiaHead> Tags(HttpContext http, string title, string description, string? section = null, bool noIndex = false) => head =>
    {
        var canonical = SiteUrl + http.Request.PathBase + http.Request.Path;
        var image = SiteUrl + "/og.png";
        head.Title(title)
            .Meta("description", description)
            .Link("canonical", canonical)
            .Meta("robots", noIndex ? "noindex, nofollow" : "index, follow")
            .Property("og:site_name", "Inertia.Net")
            .Property("og:type", section is null ? "website" : "article")
            .Property("og:title", title)
            .Property("og:description", description)
            .Property("og:url", canonical)
            .Property("og:image", image)
            .Property("og:image:type", "image/png")
            .Property("og:image:width", "1200")
            .Property("og:image:height", "630")
            .Property("og:image:alt", $"Inertia.Net: {description}")
            .Meta("twitter:card", "summary_large_image")
            .Meta("twitter:title", title)
            .Meta("twitter:description", description)
            .Meta("twitter:image", image);
        if (section is not null)
        {
            head.Property("article:section", section);
        }
    };
}
