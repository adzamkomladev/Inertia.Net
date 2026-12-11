using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

namespace Inertia.Net.Tests;

/// <summary>HTTP behavior of <see cref="InertiaResult"/> and <see cref="InertiaLocationResult"/>.</summary>
public class ResultTests
{
    private readonly Harness _harness = new();

    [Fact]
    public async Task Inertia_requests_get_a_json_page()
    {
        var context = _harness.Context().AsInertia();
        var body = await Harness.ExecuteAsync(context, Inertia.Render("Home", new InertiaProps { ["a"] = 1 }));

        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal("application/json; charset=utf-8", context.Response.ContentType);
        Assert.Equal("true", context.Response.Headers[InertiaHeaders.Inertia]);
        Assert.Equal(InertiaHeaders.PageVary, context.Response.Headers.Vary);
        Assert.Equal(System.Text.Encoding.UTF8.GetByteCount(body), context.Response.ContentLength);
        Assert.Equal("Home", (string?)Harness.ParsePage(body)["component"]);
    }

    [Fact]
    public async Task Json_pages_keep_non_ascii_text_with_the_default_http_json_options()
    {
        var context = _harness.Context().AsInertia();
        var body = await Harness.ExecuteAsync(context, Inertia.Render("Home", new InertiaProps { ["t"] = "日本語 Привет é <a>&'+`" }));

        Assert.Contains("\"t\":\"日本語 Привет é ", body, StringComparison.Ordinal);
        Assert.Equal("日本語 Привет é <a>&'+`", (string?)Harness.ParsePage(body)["props"]!["t"]);
    }

    [Fact]
    public async Task Other_requests_get_the_root_view_with_the_embedded_page()
    {
        var context = _harness.Context();
        var body = await Harness.ExecuteAsync(context, Inertia.Render("Home", new InertiaProps { ["a"] = 1 }));

        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal("text/html; charset=utf-8", context.Response.ContentType);
        Assert.False(context.Response.Headers.ContainsKey(InertiaHeaders.Inertia));
        Assert.Equal(InertiaHeaders.PageVary, context.Response.Headers.Vary);
        Assert.StartsWith("<!DOCTYPE html><html><head><meta charset=\"utf-8\"></head><body><script data-page=\"app\" type=\"application/json\">{", body, StringComparison.Ordinal);
        Assert.EndsWith("}</script><div id=\"app\"></div></body></html>", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Root_element_id_is_configurable_and_html_encoded()
    {
        var context = new Harness(o => o.RootElementId = "my\"root").Context();
        var body = await Harness.ExecuteAsync(context, Inertia.Render("Home"));
        Assert.Contains("<script data-page=\"my&quot;root\" type=\"application/json\">", body, StringComparison.Ordinal);
        Assert.Contains("<div id=\"my&quot;root\"></div>", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Status_code_can_be_overridden(bool inertia)
    {
        var context = _harness.Context();
        if (inertia)
        {
            context.AsInertia();
        }

        var result = Inertia.Render("Error", new InertiaProps { ["status"] = 503 }).WithStatusCode(503);
        await Harness.ExecuteAsync(context, result);

        Assert.Equal(503, context.Response.StatusCode);
        Assert.Equal(503, result.StatusCode);
    }

    [Fact]
    public async Task Existing_vary_values_are_kept()
    {
        var context = _harness.Context().AsInertia();
        context.Response.Headers.Vary = "Accept-Encoding";
        await Harness.ExecuteAsync(context, Inertia.Render("Home"));
        Assert.Equal(["Accept-Encoding", InertiaHeaders.PageVary], context.Response.Headers.Vary.ToArray());

        // Listed tokens are matched case-insensitively and not repeated; the rest are appended.
        var again = _harness.Context();
        again.Response.Headers.Vary = "accept, x-inertia, X-INERTIA-VERSION";
        await Harness.ExecuteAsync(again, Inertia.Render("Home"));
        Assert.Equal(
            ["accept, x-inertia, X-INERTIA-VERSION", InertiaHeaders.PageVary.Replace("X-Inertia, X-Inertia-Version, ", "", StringComparison.Ordinal)],
            again.Response.Headers.Vary.ToArray());

        // * already varies on everything.
        var wildcard = _harness.Context();
        wildcard.Response.Headers.Vary = "*";
        await Harness.ExecuteAsync(wildcard, Inertia.Render("Home"));
        Assert.Equal("*", wildcard.Response.Headers.Vary);
    }

    [Fact]
    public void Page_vary_appends_only_the_missing_headers_once()
    {
        IHeaderDictionary headers = new HeaderDictionary { [HeaderNames.Vary] = "Accept-Encoding, X-Inertia" };
        InertiaHeaders.AppendPageVary(headers);
        InertiaHeaders.AppendPageVary(headers);
        var tokens = headers.Vary.ToString().Split(',').Select(value => value.Trim()).ToArray();
        Assert.Equal(tokens.Length, tokens.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(["Accept-Encoding", .. InertiaHeaders.PageVary.Split(", ")], tokens);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Empty_vary_fields_and_tokens_are_removed(bool page)
    {
        IHeaderDictionary headers = new HeaderDictionary { ["Vary"] = new Microsoft.Extensions.Primitives.StringValues(["", "  ", "Accept-Encoding, ,"]) };
        if (page) InertiaHeaders.AppendPageVary(headers);
        else InertiaHeaders.AppendVary(headers);
        var tokens = headers.Vary.ToString().Split(',').Select(value => value.Trim()).ToArray();
        Assert.DoesNotContain("", tokens);
        Assert.Contains("Accept-Encoding", tokens);
        Assert.Equal(1, tokens.Count(value => value == "X-Inertia"));
    }

    [Fact]
    public void Page_vary_shortcut_still_observes_replaced_and_custom_headers()
    {
        IHeaderDictionary headers = new HeaderDictionary();
        InertiaHeaders.AppendPageVary(headers);
        InertiaHeaders.AppendVary(headers);
        Assert.Same(InertiaHeaders.PageVary, headers.Vary[0]);
        InertiaHeaders.AppendVary(headers, "Origin");
        Assert.Equal([InertiaHeaders.PageVary, "Origin"], headers.Vary.ToArray());
        headers.Vary = "Origin";
        InertiaHeaders.AppendVary(headers);
        Assert.Equal(["Origin", "X-Inertia"], headers.Vary.ToArray());
        headers.Vary = "*";
        InertiaHeaders.AppendVary(headers, InertiaHeaders.Purpose);
        Assert.Equal("*", headers.Vary);
    }

    [Fact]
    public void Custom_view_string_matches_streamed_markup_after_reuse()
    {
        var json = System.Text.Encoding.UTF8.GetBytes("""{"title":"héllo"}""");
        var view = new InertiaRootViewContext(_harness.Context(), "Page", "App", InertiaRootViewContext.EmptyViewData,
            json, "app&more", cspNonce: new string('a', 500));
        var output = new System.Buffers.ArrayBufferWriter<byte>();
        view.WriteBody(output);
        var html = view.GetBodyHtml();
        Array.Fill(json, (byte)'x');
        Assert.NotEqual(html, view.GetBodyHtml());
        Assert.Equal(System.Text.Encoding.UTF8.GetString(output.WrittenSpan), html);
    }

    [Fact]
    public async Task Root_view_receives_the_view_name_view_data_and_page()
    {
        var view = new CapturingRootView();
        var harness = new Harness(o => o.RootView = "default.html", configureServices: s => s.AddSingleton<IInertiaRootView>(view));

        await Harness.ExecuteAsync(harness.Context(), Inertia.Render("Home", new InertiaProps { ["a"] = 1 }).WithRootView("admin.html").WithViewData("title", "Admin"));

        Assert.Equal("admin.html", view.RootView);
        Assert.Equal("Home", view.Component);
        Assert.Equal("Admin", view.ViewData!["title"]);
        Assert.Equal(1, (int)Harness.ParsePage(view.PageJson!)["props"]!["a"]!);
        Assert.Equal($"<script data-page=\"app\" type=\"application/json\">{view.PageJson}</script><div id=\"app\"></div>", view.BodyHtml);

        await Harness.ExecuteAsync(harness.Context(), Inertia.Render("Home"));
        Assert.Equal("default.html", view.RootView);
        Assert.Empty(view.ViewData!);
    }

    [Fact]
    public async Task Endpoint_conventions_set_root_view_ssr_history_and_shares_and_the_handler_wins()
    {
        var view = new CapturingRootView();
        var harness = new Harness(o => o.Share("global", 1), configureServices: s => s.AddSingleton<IInertiaRootView>(view));
        var endpoint = new Endpoint(null, new EndpointMetadataCollection(
            new InertiaRootViewAttribute("admin.html"), new InertiaSsrAttribute(SsrMode.Disabled), new InertiaEncryptHistoryAttribute(),
            new InertiaEndpointShare("area", "admin"), new InertiaEndpointShare("user", (Func<HttpContext, object?>)(_ => "ada")),
            new InertiaEndpointShare("area", "admin-override")), "admin");

        var html = harness.Context();
        html.SetEndpoint(endpoint);
        await Harness.ExecuteAsync(html, Inertia.Render("Home"));
        Assert.Equal("admin.html", view.RootView);
        Assert.Equal(SsrMode.Disabled, view.SsrMode);

        var json = harness.Context().AsInertia();
        json.SetEndpoint(endpoint);
        var page = Harness.ParsePage(await Harness.ExecuteAsync(json, Inertia.Render("Home")));
        Assert.Equal("admin-override", (string?)page["props"]!["area"]);
        Assert.Equal("ada", (string?)page["props"]!["user"]);
        Assert.Equal(1, (int?)page["props"]!["global"]);
        Assert.True((bool?)page["encryptHistory"]);

        var own = harness.Context().AsInertia();
        own.SetEndpoint(endpoint);
        own.Inertia().Share("area", "mine").EncryptHistory(false);
        var ownPage = Harness.ParsePage(await Harness.ExecuteAsync(own, Inertia.Render("Home")));
        Assert.Equal("mine", (string?)ownPage["props"]!["area"]);
        Assert.Null(ownPage["encryptHistory"]);

        await Harness.ExecuteAsync(html, Inertia.Render("Home").WithRootView("other.html"));
        Assert.Equal("other.html", view.RootView);
    }

    [Fact]
    public async Task Lazy_endpoint_shares_filter_against_the_transformed_component_and_keep_the_shared_key()
    {
        var calls = 0;
        var harness = new Harness(o => o.ComponentTransformer = c => "Pages/" + c);
        var endpoint = new Endpoint(null, new EndpointMetadataCollection(new InertiaEndpointShare("sidebar.title",
            new InertiaLazyEndpointShare(_ => { calls++; return "Title"; }))), "page");
        async Task<System.Text.Json.Nodes.JsonObject> Render(HttpContext context)
        {
            context.SetEndpoint(endpoint);
            return Harness.ParsePage(await Harness.ExecuteAsync(context, Inertia.Render("Home", new InertiaProps { ["main"] = 1 })));
        }

        var partial = await Render(harness.Context().AsPartial("main", component: "Pages/Home"));
        Assert.Null(partial["props"]!["sidebar"]);
        Assert.Contains("sidebar", partial["sharedProps"]!.AsArray().Select(p => (string?)p));
        Assert.Equal(0, calls);
        Assert.Equal("Title", (string?)(await Render(harness.Context().AsPartial("sidebar", component: "Pages/Home")))["props"]!["sidebar"]!["title"]);
        await Render(harness.Context().AsPartial("main", component: "Other"));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Shared_abilities_check_each_policy_for_the_current_user()
    {
        var harness = new Harness(o => o.ShareAbilities("can", "Admin", "Todos.Edit"), configureServices: s => s.AddAuthorization(a =>
        {
            a.AddPolicy("Admin", p => p.RequireRole("admin"));
            a.AddPolicy("Todos.Edit", p => p.RequireAssertion(_ => true));
        }));
        var context = harness.Context().AsInertia();
        context.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Name, "ada")], "test"));

        var page = Harness.ParsePage(await Harness.ExecuteAsync(context, Inertia.Render("Home")));

        Assert.False((bool?)page["props"]!["can"]!["Admin"]);
        Assert.True((bool?)page["props"]!["can"]!["Todos.Edit"]);
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 2)]
    public async Task Unrequested_shared_factories_are_skipped_on_partial_reloads_only_when_enabled(bool skip, int expected)
    {
        var calls = 0;
        var harness = new Harness(o =>
        {
            o.Props.SkipUnrequestedSharedFactories = skip;
            o.Share("user", _ => { calls++; return "ada"; });
        });
        await Harness.ExecuteAsync(harness.Context().AsInertia(), Inertia.Render("Home", new InertiaProps { ["a"] = 1 }));
        var partial = Harness.ParsePage(await Harness.ExecuteAsync(harness.Context().AsPartial(only: "a", component: "Home"), Inertia.Render("Home", new InertiaProps { ["a"] = 1 })));
        await Harness.ExecuteAsync(harness.Context().AsPartial(only: "user", component: "Home"), Inertia.Render("Home", new InertiaProps { ["a"] = 1 }));

        Assert.Equal(expected, calls);
        Assert.Null(partial["props"]!["user"]);
        Assert.Contains("user", partial["sharedProps"]!.AsArray().Select(k => (string?)k)); // skipped, but still listed as shared

        // A partial HTML response (partial headers without X-Inertia) filters props too, so it skips the factory as well.
        var before = calls;
        await Harness.ExecuteAsync(harness.Context().WithHeader(InertiaHeaders.PartialComponent, "Home").WithHeader(InertiaHeaders.PartialData, "a"),
            Inertia.Render("Home", new InertiaProps { ["a"] = 1 }));
        Assert.Equal(skip ? before : before + 1, calls);
        Assert.Equal(1, (int?)partial["props"]!["a"]);
    }

    [Fact]
    public async Task Missing_registration_gives_a_helpful_error()
    {
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().BuildServiceProvider() };
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Inertia.Render("Home").ExecuteAsync(context));
        Assert.Contains("AddInertia", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Antiforgery_cookie_without_add_antiforgery_gives_a_helpful_error()
    {
        var app = new Microsoft.AspNetCore.Builder.ApplicationBuilder(new ServiceCollection().BuildServiceProvider());
        var ex = Assert.Throws<InvalidOperationException>(() => app.UseInertiaAntiforgeryCookie());
        Assert.Contains("services.AddAntiforgery(o => o.HeaderName = \"X-XSRF-TOKEN\")", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Location_is_a_409_for_inertia_requests_and_a_302_otherwise()
    {
        var inertia = _harness.Context().AsInertia();
        await Harness.ExecuteAsync(inertia, Inertia.Location("https://example.com/away"));
        Assert.Equal(409, inertia.Response.StatusCode);
        Assert.Equal("https://example.com/away", inertia.Response.Headers[InertiaHeaders.Location]);
        Assert.Equal(0, inertia.Response.Body.Length);

        var plain = _harness.Context();
        await Harness.ExecuteAsync(plain, Inertia.Location("https://example.com/away"));
        Assert.Equal(302, plain.Response.StatusCode);
        Assert.Equal("https://example.com/away", plain.Response.Headers.Location);
        Assert.False(plain.Response.Headers.ContainsKey(InertiaHeaders.Location));
    }

    // An oversized allowlist must not widen a partial reload into one that runs every optional and deferred loader.
    [Fact]
    public async Task An_oversized_partial_reload_resolves_no_props()
    {
        var loads = 0;
        var context = _harness.Context().AsInertia();
        context.Request.Headers[InertiaHeaders.PartialComponent] = "Page";
        context.Request.Headers[InertiaHeaders.PartialData] = string.Join(',', Enumerable.Range(0, InertiaRequest.MaxListEntries + 1).Select(i => "p" + i));
        var page = Harness.ParsePage(await Harness.ExecuteAsync(context, Inertia.Render("Page", new InertiaProps
        {
            ["optional"] = Inertia.Optional(() => { loads++; return Task.FromResult(1); }),
            ["deferred"] = Inertia.Defer(() => { loads++; return Task.FromResult(2); }),
            ["plain"] = 3,
        })));
        Assert.Equal(0, loads);
        Assert.Null(page["props"]!["optional"]);
        Assert.Null(page["props"]!["deferred"]);
        Assert.Null(page["props"]!["plain"]);
    }

    // The client does window.location = url, so only http(s) and relative URLs may reach X-Inertia-Location.
    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData(" JavaScript:alert(1)")]
    [InlineData("java\tscript:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("file:///etc/passwd")]
    public void Location_rejects_other_schemes(string url) => Assert.Throws<ArgumentException>(() => Inertia.Location(url));

    [Theory]
    [InlineData("/users/1")]
    [InlineData("users?next=a:b")]
    [InlineData("//example.com/x")]
    [InlineData("HTTPS://example.com")]
    [InlineData("http://example.com/x")]
    [InlineData("#top")]
    public void Location_accepts_http_and_relative_urls(string url) => Assert.Equal(url, Inertia.Location(url).Url);

    [Fact]
    public async Task Parallel_requests_do_not_share_per_request_state()
    {
        var harness = new Harness(o => o.Share("shared", Inertia.Prop(async ct =>
        {
            await Task.Yield();
            return "static";
        })));

        var pages = await Task.WhenAll(Enumerable.Range(0, 64).Select(async i =>
        {
            await Task.Yield();
            var page = await harness.PageAsync(
                new InertiaProps { ["n"] = Inertia.Prop(async ct => { await Task.Yield(); return i; }) },
                c =>
                {
                    var feature = c.Inertia().Share("mine", i).Flash("n", i).EncryptHistory(i % 2 == 0);
                    if (i % 3 == 0)
                    {
                        feature.WithErrors(new Dictionary<string, string> { ["field"] = $"error {i}" });
                    }

                    if (i % 2 == 1)
                    {
                        c.AsInertia();
                    }
                });
            return (i, page);
        }));

        foreach (var (i, page) in pages)
        {
            Assert.Equal(i, (int)page["props"]!["n"]!);
            Assert.Equal(i, (int)page["props"]!["mine"]!);
            Assert.Equal("static", (string?)page["props"]!["shared"]);
            Assert.Equal(i, (int)page["flash"]!["n"]!);
            Assert.Equal(i % 2 == 0, page.ContainsKey("encryptHistory"));
            JsonAssert.Equal(i % 3 == 0 ? $$"""{"field":"error {{i}}"}""" : "{}", page["props"]!["errors"]);
        }
    }

    [Fact]
    public void Endpoint_metadata_describes_html_and_json()
    {
        var builder = new RouteEndpointBuilder(_ => Task.CompletedTask, RoutePatternFactory.Parse("/"), 0);
        Populate<InertiaResult>(typeof(ResultTests).GetMethod(nameof(Endpoint_metadata_describes_html_and_json))!, builder);

        var metadata = Assert.Single(builder.Metadata.OfType<IProducesResponseTypeMetadata>());
        Assert.Equal(200, metadata.StatusCode);
        Assert.Equal(["text/html", "application/json"], metadata.ContentTypes);
    }

    private static void Populate<T>(MethodInfo method, Microsoft.AspNetCore.Builder.EndpointBuilder builder)
        where T : IEndpointMetadataProvider => T.PopulateMetadata(method, builder);

    private sealed class CapturingRootView : IInertiaRootView
    {
        public string? RootView { get; private set; }

        public SsrMode? SsrMode { get; private set; }

        public string? Component { get; private set; }

        public IReadOnlyDictionary<string, object?>? ViewData { get; private set; }

        public string? PageJson { get; private set; }

        public string? BodyHtml { get; private set; }

        public ValueTask RenderAsync(InertiaRootViewContext context)
        {
            SsrMode = context.SsrMode;
            RootView = context.RootView;
            Component = context.Component;
            ViewData = context.ViewData;
            PageJson = System.Text.Encoding.UTF8.GetString(context.PageJson.Span);
            BodyHtml = context.GetBodyHtml();
            return ValueTask.CompletedTask;
        }
    }
}
