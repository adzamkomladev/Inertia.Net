using System.Text.Json.Nodes;
using Inertia.Net;
using Microsoft.AspNetCore.DataProtection;
using static Inertia.Net.Inertia;

var builder = WebApplication.CreateBuilder();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.ClearProviders();
builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
builder.Services.AddInertia(o => o.Version = "v");
var revision = 1;
await using var app = builder.Build();
app.UseInertia();
app.MapGet("/catalog", (HttpContext http) =>
{
    var mode = http.Request.Query["mode"];
    return Render("Catalog", new InertiaProps
    {
        ["posts"] = revision,
        ["plans"] = Once(() => revision).As(mode == "versioned" ? $"plans-r{revision}" : "plans").Fresh(mode == "fresh"),
    });
});
app.MapPost("/save", (HttpContext http) =>
{
    revision++;
    http.Inertia().Flash("toast", "Saved").Share("plans", Once(() => revision).Fresh());
    return Results.Redirect("/catalog" + http.Request.QueryString);
});
app.MapGet("/counter", () => TypedResults.Ok(12));
await app.StartAsync();

foreach (var scenario in new[] { "normal", "prefetch", "background", "ajax", "partial", "fresh", "versioned" })
{
    revision = 1;
    using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(app.Urls.Single()) };
    var url = $"/catalog?mode={scenario}";
    string? key = null;
    async Task<JsonNode> PageAsync(string mode = "")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("X-Inertia", "true");
        request.Headers.Add("X-Inertia-Version", "v");
        if (key != null) request.Headers.Add("X-Inertia-Except-Once-Props", key);
        if (mode == "prefetch") request.Headers.Add("Purpose", "prefetch");
        if (mode == "partial")
        {
            request.Headers.Add("X-Inertia-Partial-Component", "Catalog");
            request.Headers.Add("X-Inertia-Partial-Data", "posts");
        }
        using var page = await client.SendAsync(request);
        return JsonNode.Parse(await page.EnsureSuccessStatusCode().Content.ReadAsStringAsync())!;
    }

    var initial = await PageAsync();
    key = initial["onceProps"]!.AsObject().Single().Key;
    using var post = new HttpRequestMessage(HttpMethod.Post, $"/save?mode={scenario}");
    post.Headers.Add("X-Inertia", "true");
    post.Headers.Add("X-Inertia-Version", "v");
    post.Headers.Add("X-Inertia-Except-Once-Props", key);
    using var result = await client.SendAsync(post);
    if ((int)result.StatusCode != 302 || result.Headers.Location?.ToString() != url)
        throw new Exception("Unexpected redirect.");

    var interim = "-";
    if (scenario is "background" or "ajax")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/counter");
        if (scenario == "ajax") request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        using var counter = await client.SendAsync(request);
        interim = await counter.EnsureSuccessStatusCode().Content.ReadAsStringAsync();
    }
    if (scenario is "partial" or "prefetch") interim = (await PageAsync(scenario))["flash"]?["toast"]?.ToString() ?? "-";
    var follow = await PageAsync();
    var toast = follow["flash"]?["toast"]?.ToString() ?? "-";
    var plans = follow["props"]!["plans"]?.ToString() ?? "omitted";
    var next = follow["onceProps"]!.AsObject().Single().Key;
    Console.WriteLine($"{Environment.Version},{scenario},{key},{interim},{toast},{plans},{next}");
    if (toast != (scenario is "partial" or "background" or "ajax" ? "-" : "Saved") ||
        plans != (scenario is "fresh" or "versioned" ? "2" : "omitted")) throw new Exception("Unexpected result.");
}
await app.StopAsync();
