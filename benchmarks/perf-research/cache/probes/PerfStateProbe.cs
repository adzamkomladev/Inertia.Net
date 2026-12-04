using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Inertia.Net.Benchmarks;

/// <summary>
/// <c>--perf-state &lt;case&gt; &lt;n&gt;</c>: per-request cost of the state cookie, previous-URL cookie and antiforgery through a real
/// pipeline (TestServer). Cases: plain (UseInertia, no cookies), state-read (a flash cookie read and cleared), state-write (POST that
/// flashes and redirects), prev-url (RememberPreviousUrl on), xsrf-always / xsrf-lazy (UseInertiaAntiforgery with its cookies), and
/// xsrf-none (same page and cookies, no antiforgery middleware).
/// </summary>
internal static class PerfStateProbe
{
    public static async Task RunAsync(string kase, int n)
    {
        var xsrf = kase.StartsWith("xsrf-", StringComparison.Ordinal) && kase != "xsrf-none";
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<IHostEnvironment>(new BenchHostEnvironment(BenchApp.CreateContentRoot()));
        builder.Services.AddAntiforgery(o => o.HeaderName = "X-XSRF-TOKEN");
        builder.Services.AddInertia(o =>
        {
            o.Version = "1";
            o.State.RememberPreviousUrl = kase == "prev-url";
        });
        var app = builder.Build();
        app.UseInertia();
        if (xsrf) app.UseInertiaAntiforgery(o => o.CookieRefresh = kase == "xsrf-lazy" ? XsrfCookieRefresh.Lazy : XsrfCookieRefresh.Always);
        var page = 0;
        app.MapGet("/page", () => Render("Home", new InertiaProps { ["title"] = "Home", ["n"] = page++ }));
        app.MapPost("/flash", (HttpContext http) => { http.Inertia().Flash("message", "Saved."); return Back("/page"); }).DisableAntiforgery();
        await app.StartAsync();
        var client = app.GetTestClient();

        // cookies for the read cases
        string? stateCookie = null, xsrfCookies = null;
        if (kase == "state-read")
        {
            var r = await client.PostAsync("/flash", null);
            stateCookie = r.Headers.GetValues("Set-Cookie").First(c => c.StartsWith(".Inertia.State=", StringComparison.Ordinal)).Split(';')[0];
            Console.WriteLine($"state cookie: {stateCookie.Length} chars");
        }

        if (kase.StartsWith("xsrf-", StringComparison.Ordinal))
        {
            // the antiforgery cookie pair from a first page load with the middleware
            var r = await IssueAsync(app);
            xsrfCookies = r;
        }

        HttpRequestMessage Request() => kase switch
        {
            "state-write" => new HttpRequestMessage(HttpMethod.Post, "/flash"),
            _ => new HttpRequestMessage(HttpMethod.Get, "/page") { Headers = { { "X-Inertia", "true" }, { "X-Inertia-Version", "1" }, { "Accept", "text/html" } } },
        };

        async Task Run()
        {
            using var request = Request();
            var cookies = string.Join("; ", new[] { stateCookie, xsrfCookies }.Where(c => c is not null));
            if (cookies.Length > 0) request.Headers.Add("Cookie", cookies);
            using var response = await client.SendAsync(request);
            await response.Content.CopyToAsync(Stream.Null);
        }

        for (var i = 0; i < 3000; i++) await Run();
        Thread.Sleep(500);
        var before = GC.GetTotalAllocatedBytes(true);
        var t0 = Stopwatch.GetTimestamp();
        for (var i = 0; i < n; i++) await Run();
        Console.WriteLine($"state {kase} n={n}: {Stopwatch.GetElapsedTime(t0).TotalMicroseconds / Math.Max(1, n):F2} us/op; {(GC.GetTotalAllocatedBytes(true) - before) / (double)Math.Max(1, n):F0} B/op");
        await app.StopAsync();
    }

    // A page load through antiforgery (Always) on its own app instance sharing the key ring would differ; instead take the pair from this
    // app: a first request with Accept text/html issues the antiforgery cookie and XSRF-TOKEN.
    private static async Task<string> IssueAsync(WebApplication app)
    {
        var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/page") { Headers = { { "Accept", "text/html" } } };
        using var response = await client.SendAsync(request);
        var cookies = response.Headers.TryGetValues("Set-Cookie", out var set) ? set.Select(c => c.Split(';')[0]).ToArray() : [];
        Console.WriteLine($"issued cookies: {string.Join(", ", cookies.Select(c => c.Split('=')[0] + $"({c.Length})"))}");
        return string.Join("; ", cookies);
    }
}
