using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace Inertia.Net.Testing.Tests;

public class NewAssertionTests
{
    [Fact]
    public async Task Endpoint_policy_checks_route_group_inheritance_and_cache_conflicts()
    {
        await using var app = WebApplication.CreateSlimBuilder().Build();
        var group = app.MapGroup("/account").WithInertiaSensitive().WithInertiaSsr(SsrMode.Disabled);
        group.MapGet("/profile", () => "private");
        group.MapGet("/cached", () => "conflict").CacheInertiaOutput();
        app.MapGet("/public", () => "public");
        var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(s => s.Endpoints)
            .OfType<RouteEndpoint>().ToDictionary(e => e.RoutePattern.RawText!);
        endpoints["/account/profile"].AssertInertiaPolicy(true, SsrMode.Disabled);
        endpoints["/public"].AssertInertiaPolicy(false);
        Assert.Throws<InertiaAssertionException>(() => endpoints["/public"].AssertInertiaPolicy(true));
        Assert.Throws<InertiaAssertionException>(() => endpoints["/account/profile"].AssertInertiaPolicy(true, SsrMode.Required));
        Assert.Throws<InertiaAssertionException>(() => endpoints["/account/cached"].AssertInertiaPolicy(true));
    }

    [Fact]
    public async Task No_store_requires_the_directive_in_addition_to_history_encryption()
    {
        const string json = """{"component":"A","url":"/","props":{},"encryptHistory":true}""";
        var ct = TestContext.Current.CancellationToken;
        using var first = ParsingTests.JsonResponse(json);
        await Assert.ThrowsAsync<InertiaAssertionException>(() => first.AssertInertiaAsync(p => p.NoStore(), ct));
        using var second = ParsingTests.JsonResponse(json);
        second.Headers.Add("Cache-Control", "private, no-store");
        var page = await second.AssertInertiaAsync(p => p.NoStore().EncryptsHistory(), ct);
        Assert.True(page.NoStore);
    }

    [Fact]
    public async Task Moving_data_to_deferred_groups_cannot_hide_a_total_payload_regression()
    {
        const string initial = """{"component":"A","url":"/","props":{"shared":"é"},"deferredProps":{"one":["a"],"two":["b"]}}""";
        const string first = """{"component":"A","url":"/","props":{"shared":"é","a":42}}""";
        const string second = """{"component":"A","url":"/","props":{"shared":"é","b":"private-value"}}""";
        using var visit = ParsingTests.JsonResponse(initial);
        var page = await visit.GetInertiaPageAsync(TestContext.Current.CancellationToken);
        var paths = new List<string>();
        using var client = new HttpClient(new Handler(request =>
        {
            var path = request.Headers.GetValues("X-Inertia-Partial-Data").Single();
            paths.Add(path);
            return ParsingTests.JsonResponse(path == "a" ? first : second);
        })) { BaseAddress = new Uri("https://example.test") };
        var report = await page.MeasureVisitAsync(client, group => group is null ? 2 : 1, group => group is null ? 0 : 1,
            TestContext.Current.CancellationToken);

        Assert.Equal(["a", "b"], paths);
        Assert.Equal(new string?[] { null, "one", "two" }, report.Responses.Select(r => r.Group));
        Assert.Equal(4, report.Queries);
        Assert.Equal(2, report.Loaders);
        Assert.Equal(["shared"], report.Responses[2].RepeatedProps);
        var total = System.Text.Encoding.UTF8.GetByteCount(initial + first + second);
        Assert.Equal(total, report.PageJsonBytes);
        report.PageJsonAtMost(total).PropJsonAtMost("shared", 12).PropJsonAtMost("a", 2);
        new AssertableInertia(page).PageJsonAtMost(100);
        var failure = Assert.Throws<InertiaAssertionException>(() => report.PageJsonAtMost(100));
        Assert.Contains("two:", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("private-value", failure.Message, StringComparison.Ordinal);
        Assert.Throws<InertiaAssertionException>(() => report.PropJsonAtMost("shared", 11));
    }

    private static AssertableInertia Make() => new(ParsingTests.JsonResponse("""
        {"component":"A","url":"/","props":{"items":[],"feed":[],"tree":{}},
         "mergeProps":["items"],"prependProps":["feed"],"deepMergeProps":["tree"],"matchPropsOn":["items.id"],
         "rescuedProps":["stats"],"onceProps":{"plans":{"prop":"plans","expiresAt":null}},"encryptHistory":true}
        """).GetInertiaPageAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult());

    [Fact]
    public async Task Payload_budget_measures_original_utf8_json_on_initial_and_json_visits()
    {
        const string json = """{"component":"A", "url":"/", "props":{"text":"é\u0026","literal.key":null}}""";
        using var visit = ParsingTests.JsonResponse(json);
        using var first = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($"<main>{new string('x', 1000)}<script data-page=\"app\" type=\"application/json\">{json}</script></main>",
                System.Text.Encoding.UTF8, "text/html"),
        };
        var bytes = System.Text.Encoding.UTF8.GetByteCount(json);
        foreach (var response in new[] { first, visit })
        {
            var page = await response.AssertInertiaAsync(p => p.PageJsonAtMost(bytes)
                .PropJsonAtMost("text", 10).PropJsonAtMost("literal.key", 4), TestContext.Current.CancellationToken);
            Assert.Equal(bytes, page.PageJsonBytes);
            Assert.Contains("[A]", Assert.Throws<InertiaAssertionException>(() => new AssertableInertia(page).PageJsonAtMost(bytes - 1)).Message,
                StringComparison.Ordinal);
            Assert.Contains("[10]", Assert.Throws<InertiaAssertionException>(() => new AssertableInertia(page).PropJsonAtMost("text", 9)).Message,
                StringComparison.Ordinal);
            Assert.Contains("has no prop", Assert.Throws<InertiaAssertionException>(() => new AssertableInertia(page).PropJsonAtMost("missing", 4)).Message,
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_visit_only_advertises_once_props_that_are_present_and_not_expired()
    {
        using var original = ParsingTests.JsonResponse("""
            {"component":"A","url":"/","version":"v1","props":{"plans":null,"old":1,"future":2},
             "onceProps":{"custom":{"prop":"plans","expiresAt":null},"deferred":{"prop":"notLoaded","expiresAt":null},
                          "retired":{"prop":"old","expiresAt":1000},"future":{"prop":"future","expiresAt":2000}}}
            """);
        var page = await original.GetInertiaPageAsync(TestContext.Current.CancellationToken);
        using var client = new HttpClient(new Handler(request =>
        {
            Assert.Equal("v1", request.Headers.GetValues("X-Inertia-Version").Single());
            Assert.Equal("custom,future", request.Headers.GetValues("X-Inertia-Except-Once-Props").Single());
            Assert.False(request.Headers.Contains("X-Inertia-Partial-Component"));
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));
        using var next = await page.VisitWithOncePropsAsync(client, "http://localhost/b", new FixedClock(), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(1000);
    }

    [Fact]
    public void Prop_lists_and_history_flags()
    {
        Make().HasMerge("items").HasPrepend("feed").HasDeepMerge("tree").HasMatchOn("items.id").HasRescued("stats").HasOnce("plans")
            .EncryptsHistory().ClearsHistory(false);
        Assert.Equal("Merge prop [feed] was not found; listed: [items].", Assert.Throws<InertiaAssertionException>(() => Make().HasMerge("feed")).Message);
        Assert.Throws<InertiaAssertionException>(() => Make().HasOnce("items"));
        Assert.Throws<InertiaAssertionException>(() => Make().ClearsHistory());
    }

    [Fact]
    public void Redirect_and_location_assertions()
    {
        var redirect = new HttpResponseMessage(HttpStatusCode.SeeOther) { RequestMessage = new HttpRequestMessage(HttpMethod.Post, "http://localhost/users") };
        redirect.Headers.Location = new Uri("http://localhost/users?page=2");
        redirect.AssertRedirect().AssertRedirect("/users?page=2").AssertRedirect("http://localhost/users?page=2");
        Assert.Throws<InertiaAssertionException>(() => redirect.AssertRedirect("/other"));
        Assert.Throws<InertiaAssertionException>(() => new HttpResponseMessage(HttpStatusCode.OK).AssertRedirect());

        var location = new HttpResponseMessage(HttpStatusCode.Conflict);
        location.Headers.Add("X-Inertia-Location", "https://other.example/");
        location.AssertInertiaLocation("https://other.example/");
        Assert.Throws<InertiaAssertionException>(() => location.AssertInertiaLocation("/x"));
        Assert.Throws<InertiaAssertionException>(() => redirect.AssertInertiaLocation());
    }

    [Fact]
    public async Task Follow_redirect_sends_an_inertia_get_relative_to_the_request()
    {
        HttpRequestMessage? sent = null;
        using var client = new HttpClient(new Handler(r => { sent = r; return new HttpResponseMessage(HttpStatusCode.OK); }));
        var redirect = new HttpResponseMessage(HttpStatusCode.Found) { RequestMessage = new HttpRequestMessage(HttpMethod.Post, "http://localhost/users/1") };
        redirect.Headers.Location = new Uri("/users", UriKind.Relative);

        await redirect.FollowRedirectAsync(client, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Get, sent!.Method);
        Assert.Equal("http://localhost/users", sent.RequestUri!.ToString());
        Assert.Equal("true", sent.Headers.GetValues("X-Inertia").Single());

        var versioned = new HttpResponseMessage(HttpStatusCode.SeeOther) { RequestMessage = new HttpRequestMessage(HttpMethod.Put, "http://localhost/a") };
        versioned.RequestMessage.Headers.Add("X-Inertia-Version", "v7");
        versioned.Headers.Location = new Uri("/a", UriKind.Relative);
        await versioned.FollowRedirectAsync(client, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("v7", sent.Headers.GetValues("X-Inertia-Version").Single());

        var moved = new HttpResponseMessage(HttpStatusCode.MovedPermanently) { RequestMessage = new HttpRequestMessage(HttpMethod.Delete, "http://localhost/a") };
        moved.Headers.Location = new Uri("/b", UriKind.Relative);
        await Assert.ThrowsAsync<InertiaAssertionException>(() => moved.FollowRedirectAsync(client, cancellationToken: TestContext.Current.CancellationToken));

        var preserving = new HttpResponseMessage(HttpStatusCode.TemporaryRedirect) { RequestMessage = new HttpRequestMessage(HttpMethod.Post, "http://localhost/a") };
        preserving.Headers.Location = new Uri("/b", UriKind.Relative);
        await Assert.ThrowsAsync<InertiaAssertionException>(() => preserving.FollowRedirectAsync(client, cancellationToken: TestContext.Current.CancellationToken));

        var head = new HttpResponseMessage(HttpStatusCode.Found) { RequestMessage = new HttpRequestMessage(HttpMethod.Head, "http://localhost/a") };
        head.Headers.Location = new Uri("/b", UriKind.Relative);
        await Assert.ThrowsAsync<InertiaAssertionException>(() => head.FollowRedirectAsync(client, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.NoContent)]
    public void Offline_receipts_require_one_matching_operation_and_no_storage(HttpStatusCode status)
    {
        using var response = new HttpResponseMessage(status);
        var operation = Guid.NewGuid();
        response.Headers.Add("X-Operation-Id", operation.ToString());
        Assert.Throws<InertiaAssertionException>(() => response.AssertOfflineReceipt(operation));
        response.Headers.Add("Cache-Control", "no-store");
        Assert.Same(response, response.AssertOfflineReceipt(operation));
        Assert.Throws<InertiaAssertionException>(() => response.AssertOfflineReceipt(Guid.NewGuid()));
        response.StatusCode = HttpStatusCode.Conflict;
        Assert.Throws<InertiaAssertionException>(() => response.AssertOfflineReceipt(operation));
        response.StatusCode = status;
        response.Headers.Add("X-Operation-Id", operation.ToString());
        Assert.Throws<InertiaAssertionException>(() => response.AssertOfflineReceipt(operation));
    }

    [Fact]
    public async Task Live_disconnect_assertions_are_user_specific()
    {
        var recorder = new LiveRecorder();
        IInertiaLiveBroadcaster broadcaster = recorder;
        await broadcaster.DisconnectAsync("a:42", TestContext.Current.CancellationToken);
        recorder.AssertDisconnectRequested("a:42");
        Assert.Throws<InertiaAssertionException>(() => recorder.AssertDisconnectRequested("b:42"));
        recorder.Clear();
        Assert.Throws<InertiaAssertionException>(() => recorder.AssertDisconnectRequested("a:42"));
    }

    [Fact]
    public async Task Live_recorder_and_fake_backplane_assert_publishes()
    {
        var recorder = new LiveRecorder();
        var message = new LiveMessage(new LiveEvent("OrderShipped", LiveChannel.Private("orders.1")), JsonDocument.Parse("""{"__inertia":{"event":"OrderShipped"}}""").RootElement);
        await recorder.PublishAsync(message, TestContext.Current.CancellationToken);
        Assert.Same(message, recorder.AssertPublished("private:orders.1", "OrderShipped"));
        Assert.Throws<InertiaAssertionException>(() => recorder.AssertPublished("private:orders.2", "OrderShipped"));

        var backplane = new FakeBackplane();
        await backplane.PublishAsync(message.Channel, LiveWire.Write(message), TestContext.Current.CancellationToken);
        Assert.Equal("OrderShipped", backplane.AssertPublished("private:orders.1", "OrderShipped").Event);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond(request));
    }
}
