using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using static Inertia.Net.Inertia;

namespace Inertia.Net.Tests;

public sealed class SsrGatewayTests
{
    [Fact]
    public void Production_requirements_check_each_mount_and_omit_rejected_destinations()
    {
        var services = new ServiceCollection();
        services.AddInertia();
        services.AddInertia("admin", o =>
        {
            o.Ssr.Mode = SsrMode.Preferred;
            o.Ssr.StrictConfiguration = o.Ssr.ReduceLogDetails = true;
            o.Ssr.Urls.Add("https://render.example.test");
            o.Ssr.Urls.Add("https://other.example.test");
        });
        services.AddInertia("shop", o => o.Ssr.Mode = SsrMode.Required);
        services.RequireProductionInertiaSsr((mount, uri) => mount == "admin" && uri.Host == "render.example.test");
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptionsMonitor<InertiaOptions>>();
        Assert.Equal(SsrMode.Disabled, options.CurrentValue.Ssr.Mode);
        var denied = Assert.Throws<OptionsValidationException>(() => options.Get("admin"));
        Assert.Contains("admin", denied.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("example.test", denied.Message, StringComparison.Ordinal);
        Assert.Throws<OptionsValidationException>(() => options.Get("shop"));
    }

    [Theory]
    [InlineData("http://renderer.test:13714")]
    [InlineData("http://renderer.test:13714/")]
    public async Task Production_urls_and_named_client_customizations_survive_rendering(string url)
    {
        var seen = 0;
        var handler = new FakeHandler((request, _) =>
        {
            Assert.Equal("http://renderer.test:13714/render", request.RequestUri!.AbsoluteUri);
            Assert.Equal("custom", Assert.Single(request.Headers.GetValues("X-Renderer")));
            Interlocked.Increment(ref seen);
            return Task.FromResult(Json(HttpStatusCode.OK, $$"""{"head":[],"body":{{SsrBodyJson}}}"""));
        });
        var harness = new Harness(options =>
        {
            options.Ssr.Mode = SsrMode.Preferred;
            options.Ssr.Urls.Add(url);
        }, configureServices: services => services.AddHttpClient(InertiaSsr.HttpClientName, client => client.DefaultRequestHeaders.Add("X-Renderer", "custom"))
            .ConfigurePrimaryHttpMessageHandler(() => handler));
        Assert.Contains("data-server-rendered", await GetAsync(harness), StringComparison.Ordinal);
        Assert.Equal(1, seen);
        var sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("Home", (string?)System.Text.Json.Nodes.JsonNode.Parse(sent.Body)!["component"]);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failure_notification_reports_page_details_once_and_keeps_the_response_policy(bool required)
    {
        var events = new List<SsrRenderFailed>();
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(HttpStatusCode.InternalServerError,
            """{"error":"window is not defined","type":"browser-api","hint":"Use a lifecycle hook","browserApi":"window","sourceLocation":"Home.tsx:4","stack":"trace"}""")));
        var harness = Create(handler, options =>
        {
            options.Mode = required ? SsrMode.Required : SsrMode.Preferred;
            options.OnRenderFailed = events.Add;
        });
        if (required) await Assert.ThrowsAsync<InertiaSsrException>(() => GetAsync(harness, "/example"));
        else AssertClientRendered(await GetAsync(harness, "/example"));
        var failure = Assert.Single(events);
        Assert.Equal("/example", failure.Url);
        Assert.Equal("Home", failure.Component);
        Assert.Equal("window is not defined", failure.Error);
        Assert.Equal("Use a lifecycle hook", failure.Hint);
        Assert.Equal("window", failure.BrowserApi?.GetString());
        Assert.Equal("browser-api", failure.Type);
        Assert.Equal("trace", failure.Stack);
        Assert.Equal("Home.tsx:4", failure.SourceLocation?.GetString());
        Assert.NotEqual(default, failure.Timestamp);
        var populated = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(failure, InertiaJsonContext.Default.SsrRenderFailed))!;
        Assert.Equal("Home", (string?)populated["component"]);
        Assert.Equal("/example", (string?)populated["url"]);
        Assert.Equal("browser-api", (string?)populated["type"]);
        Assert.Equal("window is not defined", (string?)populated["error"]);
        Assert.Equal("Use a lifecycle hook", (string?)populated["hint"]);
        Assert.Equal("window", (string?)populated["browserApi"]);
        Assert.Equal("trace", (string?)populated["stack"]);
        Assert.Equal("Home.tsx:4", (string?)populated["sourceLocation"]);
        var minimal = new SsrRenderFailed { Error = "error", Type = "render", Timestamp = DateTimeOffset.UtcNow };
        var json = System.Text.Json.JsonSerializer.Serialize(minimal, InertiaJsonContext.Default.SsrRenderFailed);
        Assert.DoesNotContain("sourceLocation", json, StringComparison.Ordinal);
        Assert.Contains("\"timestamp\":", json, StringComparison.Ordinal);
        foreach (var key in new[] { "component", "url", "browserApi", "stack" })
            Assert.DoesNotContain("\"" + key + "\"", json, StringComparison.Ordinal);
    }

    private const string SsrBody = "<script data-page=\"app\" type=\"application/json\">{\"component\":\"Home\"}</script><div data-server-rendered=\"true\" id=\"app\"><h1>Hi</h1></div>";

    [Fact]
    public async Task Renders_create_the_http_client_once_and_keep_its_configuration()
    {
        var tagged = 0;
        var handler = new FakeHandler((request, _) =>
        {
            if (request.Headers.Contains("X-Tagged")) tagged++;
            return Task.FromResult(Json(HttpStatusCode.OK, $$"""{"head":[],"body":{{SsrBodyJson}}}"""));
        });
        var created = new List<string>();
        var harness = new Harness(options =>
        {
            options.Ssr.Mode = SsrMode.Preferred;
            options.Ssr.Urls.Add("http://renderer.test:13714");
        }, configureServices: services =>
        {
            services.AddTransient<TagHandler>();
            services.AddHttpClient(InertiaSsr.HttpClientName, client => client.DefaultRequestHeaders.Add("X-Renderer", "custom"))
                .AddHttpMessageHandler<TagHandler>()
                .ConfigurePrimaryHttpMessageHandler(() => handler);
            var original = services.Single(d => d.ServiceType == typeof(IHttpClientFactory));
            services.Remove(original);
            services.AddSingleton<IHttpClientFactory>(sp => new CountingFactory((IHttpClientFactory)original.ImplementationFactory!(sp), created));
        });

        for (var i = 0; i < 3; i++) Assert.Contains("data-server-rendered", await GetAsync(harness), StringComparison.Ordinal);

        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(3, tagged); // the delegating handler and default header still apply to every render
        Assert.Equal(1, created.Count(name => name == SsrGateway.HttpClientName));
    }

    private sealed class TagHandler : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("custom", Assert.Single(request.Headers.GetValues("X-Renderer")));
            request.Headers.Add("X-Tagged", "yes");
            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class CountingFactory(IHttpClientFactory inner, List<string> created) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            lock (created) created.Add(name);
            return inner.CreateClient(name);
        }
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri Uri, string Body, string? ContentType)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method, request.RequestUri!, body, request.Content?.Headers.ContentType?.ToString()));
            return await respond(request, cancellationToken);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static FakeHandler Ok(string json = $$"""{"head":["<title>SSR</title>","<meta name=\"a\">"],"body":{{SsrBodyJson}}}""") => new((_, _) => Task.FromResult(Json(HttpStatusCode.OK, json)));

    private const string SsrBodyJson = "\"<script data-page=\\\"app\\\" type=\\\"application/json\\\">{\\\"component\\\":\\\"Home\\\"}</script><div data-server-rendered=\\\"true\\\" id=\\\"app\\\"><h1>Hi</h1></div>\"";

    private static Harness Create(FakeHandler handler, Action<SsrOptions>? configure = null, Action<InertiaOptions>? options = null) =>
        new(
            o =>
            {
                o.Ssr.Mode = SsrMode.Preferred;
                configure?.Invoke(o.Ssr);
                options?.Invoke(o);
            },
            configureServices: s => s.AddHttpClient(SsrGateway.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => handler));

    private static async Task<string> GetAsync(Harness harness, string url = "/", bool inertia = false)
    {
        var context = harness.Context(url);
        if (inertia)
        {
            context.AsInertia();
        }

        return await Harness.ExecuteAsync(context, Render("Home", new InertiaProps { ["a"] = 1 }));
    }

    private static void AssertClientRendered(string html)
    {
        Assert.Contains("<script data-page=\"app\" type=\"application/json\">", html, StringComparison.Ordinal);
        Assert.EndsWith("</script><div id=\"app\"></div></body></html>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-server-rendered", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Response_limit_covers_declared_and_streamed_success_and_error_bodies(bool streamed, bool error)
    {
        const string body = """{"head":[],"body":"SSR","error":"detail","type":"http"}""";
        var length = Encoding.UTF8.GetByteCount(body);
        var handler = new FakeHandler((_, _) =>
        {
            HttpContent content = streamed ? new StreamContent(new NonSeekableStream(Encoding.UTF8.GetBytes(body))) : new StringContent(body);
            // A misleading short length must not bypass the stream limit.
            if (streamed) content.Headers.ContentLength = 1;
            return Task.FromResult(new HttpResponseMessage(error ? HttpStatusCode.InternalServerError : HttpStatusCode.OK) { Content = content });
        });
        var harness = Create(handler, s => s.MaxResponseBytes = length - 1);
        AssertClientRendered(await GetAsync(harness));
        Assert.Contains(harness.Logs.Entries, e => e.Message.Contains("response-too-large", StringComparison.Ordinal));
        var throwing = Create(handler, s => { s.MaxResponseBytes = length - 1; s.Mode = SsrMode.Required; });
        var exception = await Assert.ThrowsAsync<InertiaSsrException>(() => GetAsync(throwing));
        Assert.Equal("response-too-large", exception.Type);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Response_at_or_below_the_limit_renders(int extra)
    {
        const string body = """{"head":[],"body":"SSR"}""";
        var handler = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new NonSeekableStream(Encoding.UTF8.GetBytes(body))),
        }));
        var html = await GetAsync(Create(handler, s => s.MaxResponseBytes = Encoding.UTF8.GetByteCount(body) + extra));
        Assert.Contains("SSR", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-page", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("\r\n")]
    [InlineData("{}")]
    [InlineData("garbage")]
    public void Render_parser_requires_end_of_input(string suffix)
    {
        using var render = SsrGateway.ParseRender(System.Text.Encoding.UTF8.GetBytes("{\"body\":\"ok\"}" + suffix));
        Assert.Equal(string.IsNullOrWhiteSpace(suffix), render is not null);
    }

    [Fact]
    public void Ssr_options_have_one_authoritative_timeout_and_validate_limits()
    {
        var harness = new Harness(o => o.Ssr.Timeout = TimeSpan.FromSeconds(180));
        Assert.Equal(Timeout.InfiniteTimeSpan, harness.Services.GetRequiredService<IHttpClientFactory>().CreateClient(SsrGateway.HttpClientName).Timeout);
        var invalid = new Harness(o => o.Ssr.MaxResponseBytes = 0);
        Assert.Throws<Microsoft.Extensions.Options.OptionsValidationException>(() => invalid.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<InertiaOptions>>().Value);
        var infinite = new Harness(o => o.Ssr.Timeout = Timeout.InfiniteTimeSpan);
        Assert.Equal(Timeout.InfiniteTimeSpan, infinite.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<InertiaOptions>>().Value.Ssr.Timeout);
    }

    [Fact]
    public async Task Connect_timeout_bounds_an_unreachable_renderer_with_infinite_render_deadline()
    {
        var harness = new Harness(o =>
        {
            o.Ssr.Mode = SsrMode.Required;
            o.Ssr.Timeout = Timeout.InfiniteTimeSpan;
            o.Ssr.ConnectTimeout = TimeSpan.FromMilliseconds(50);
            o.Ssr.Urls.Add("http://10.255.255.1:9");
        }, configureServices: services => services.PostConfigure<HttpClientFactoryOptions>(SsrGateway.HttpClientName,
            options => options.HttpMessageHandlerBuilderActions.Add(builder =>
                // Make connection establishment deterministic even on hosts that immediately refuse this address.
                ((SocketsHttpHandler)builder.PrimaryHandler).ConnectCallback = async (_, cancellationToken) =>
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                    return Stream.Null;
                })));
        var exception = await Assert.ThrowsAsync<InertiaSsrException>(() => GetAsync(harness)
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Equal("connection", exception.Type);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    [InlineData(2147483648)]
    public void Connect_timeout_rejects_unsupported_values(double milliseconds)
    {
        var harness = new Harness(o => o.Ssr.ConnectTimeout = TimeSpan.FromMilliseconds(milliseconds));
        Assert.Throws<OptionsValidationException>(() => harness.Services.GetRequiredService<IOptions<InertiaOptions>>().Value);
    }

    [Fact]
    public void Connect_timeout_may_be_disabled_or_configured()
    {
        foreach (var timeout in new[] { Timeout.InfiniteTimeSpan, TimeSpan.FromSeconds(1) })
        {
            var harness = new Harness(o => o.Ssr.ConnectTimeout = timeout);
            var handler = harness.Services.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(SsrGateway.HttpClientName);
            while (handler is DelegatingHandler delegating) handler = delegating.InnerHandler!;
            Assert.Equal(timeout, Assert.IsType<SocketsHttpHandler>(handler).ConnectTimeout);
        }
    }

    private sealed class NonSeekableStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Invalid_json_does_not_bypass_the_actual_response_limit(bool error)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(error ? HttpStatusCode.InternalServerError : HttpStatusCode.OK)
        {
            Content = new StreamContent(new NonSeekableStream(Encoding.UTF8.GetBytes("!" + new string('x', 40000)))),
        }));
        var throwing = Create(handler, s => { s.MaxResponseBytes = 20000; s.Mode = SsrMode.Required; });
        var exception = await Assert.ThrowsAsync<InertiaSsrException>(() => GetAsync(throwing));
        Assert.Equal("response-too-large", exception.Type);
    }

    [Fact]
    public async Task Success_joins_head_and_echoes_the_body_verbatim()
    {
        var handler = Ok();
        var html = await GetAsync(Create(handler));

        Assert.Equal($"<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>SSR</title>\n<meta name=\"a\"></head><body>{SsrBody}</body></html>", html);
        Assert.Equal(1, html.Split("<script data-page").Length - 1);
    }

    [Fact]
    public async Task Posts_the_page_json_to_render()
    {
        var handler = Ok();
        var harness = Create(handler, s => s.Urls.Add("http://ssr.test:1234/"));
        var html = await GetAsync(harness);
        await GetAsync(harness); // the content type header value is shared between requests

        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, r => Assert.Equal("application/json; charset=utf-8", r.ContentType));
        var request = handler.Requests[0];
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("http://ssr.test:1234/render", request.Uri.ToString());
        var page = Harness.ParsePage(await GetAsync(new Harness(), "/"));
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(page, System.Text.Json.Nodes.JsonNode.Parse(request.Body)));
        Assert.Contains("data-server-rendered", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dev_server_renders_through_the_vite_endpoint()
    {
        var handler = Ok();
        await GetAsync(Create(handler, options: o => o.Vite.DevServerUrl = "http://localhost:5173"));

        Assert.Equal("http://localhost:5173/__inertia_ssr", Assert.Single(handler.Requests).Uri.ToString());
    }

    [Fact]
    public async Task Structured_500_falls_back_to_client_rendering_and_logs_a_warning()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(HttpStatusCode.InternalServerError, """{"error":"window is not defined","type":"browser-api","hint":"Guard it with typeof window","browserApi":"window","sourceLocation":"Home.tsx:4"}""")));
        var harness = Create(handler);
        AssertClientRendered(await GetAsync(harness));

        var warning = Assert.Single(harness.Logs.Entries, e => e.Level == LogLevel.Warning);
        Assert.Contains("browser-api", warning.Message, StringComparison.Ordinal);
        Assert.Contains("Guard it with typeof window", warning.Message, StringComparison.Ordinal);
        Assert.Contains("window is not defined", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unstructured_failure_and_invalid_success_fall_back()
    {
        foreach (var handler in new[]
        {
            new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("<html>nginx</html>") })),
            Ok(""),
            Ok("{not json"),
            Ok("""{"head":[],"body":""}"""),
        })
        {
            var harness = Create(handler);
            AssertClientRendered(await GetAsync(harness));
            Assert.Single(harness.Logs.Entries, e => e.Level == LogLevel.Warning);
        }
    }

    [Fact]
    public async Task Timeout_falls_back_and_logs_the_type()
    {
        var handler = new FakeHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return null!;
        });
        var harness = Create(handler, s => s.Timeout = TimeSpan.FromMilliseconds(50));
        AssertClientRendered(await GetAsync(harness));

        Assert.Contains("(timeout)", Assert.Single(harness.Logs.Entries, e => e.Level == LogLevel.Warning).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Connection_refused_falls_back_and_logs_the_type()
    {
        var handler = new FakeHandler((_, _) => throw new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused"));
        var harness = Create(handler);
        AssertClientRendered(await GetAsync(harness));

        Assert.Contains("(connection)", Assert.Single(harness.Logs.Entries, e => e.Level == LogLevel.Warning).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Misconfigured_url_falls_back_instead_of_failing_the_page()
    {
        // What a handler might throw for a request it cannot send at all.
        var harness = Create(new FakeHandler((_, _) => throw new NotSupportedException("The 'localhost' scheme is not supported.")));
        AssertClientRendered(await GetAsync(harness));

        Assert.Contains("(unknown)", Assert.Single(harness.Logs.Entries, e => e.Level == LogLevel.Warning).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Aborted_request_is_not_treated_as_a_timeout()
    {
        var handler = new FakeHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return null!;
        });
        var harness = Create(handler);
        var context = harness.Context();
        using var aborted = new CancellationTokenSource(50);
        context.RequestAborted = aborted.Token;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Harness.ExecuteAsync(context, Render("Home", new InertiaProps())));
    }

    [Fact]
    public async Task Required_mode_throws_with_type_and_hint()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(HttpStatusCode.InternalServerError, """{"error":"boom","type":"component-resolution","hint":"Check the page path"}""")));
        var ex = await Assert.ThrowsAsync<InertiaSsrException>(() => GetAsync(Create(handler, s => s.Mode = SsrMode.Required)));

        Assert.Equal("component-resolution", ex.Type);
        Assert.Equal("Check the page path", ex.Hint);

        var connection = new FakeHandler((_, _) => throw new HttpRequestException("refused"));
        var inner = await Assert.ThrowsAsync<InertiaSsrException>(() => GetAsync(Create(connection, s => s.Mode = SsrMode.Required)));
        Assert.Equal("connection", inner.Type);
        Assert.IsType<HttpRequestException>(inner.InnerException);
    }

    [Fact]
    public async Task Required_failure_message_and_type_are_bounded()
    {
        var text = new string('x', 4096);
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(HttpStatusCode.InternalServerError,
            $$"""{"error":"{{text}}","type":"{{text}}","hint":"{{text}}"}""")));
        var exception = await Assert.ThrowsAsync<InertiaSsrException>(() => GetAsync(Create(handler, s => s.Mode = SsrMode.Required)));
        Assert.True(exception.Message.Length <= 2049);
        Assert.True(exception.Type!.Length <= 2049);
        Assert.True(exception.Hint!.Length <= 2049);
    }

    [Fact]
    public async Task Required_connection_failure_keeps_renderer_address_in_logs_only()
    {
        const string endpoint = "http://internal-renderer.test:1234";
        var harness = Create(new FakeHandler((_, _) => throw new HttpRequestException("connection refused")),
            s => { s.Mode = SsrMode.Required; s.Urls.Add(endpoint); });
        var exception = await Assert.ThrowsAsync<InertiaSsrException>(() => GetAsync(harness));
        Assert.DoesNotContain(endpoint, exception.Message, StringComparison.Ordinal);
        Assert.Contains(harness.Logs.Entries, e => e.Message.Contains(endpoint, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Required_renderer_error_does_not_echo_internal_details_in_public_message()
    {
        const string endpoint = "http://internal-renderer.test:1234";
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(HttpStatusCode.InternalServerError,
            $$"""{"error":"Failed at {{endpoint}} token=secret","type":"{{endpoint}}","hint":"{{endpoint}}"}""")));
        var exception = await Assert.ThrowsAsync<InertiaSsrException>(() => GetAsync(Create(handler, s => s.Mode = SsrMode.Required)));
        Assert.DoesNotContain(endpoint, exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("token=secret", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Required_missing_bundle_does_not_echo_internal_path_in_public_message()
    {
        const string bundle = "/private/deployment/ssr/missing.mjs";
        var exception = await Assert.ThrowsAsync<InertiaSsrException>(() => GetAsync(Create(Ok(), s =>
        {
            s.Mode = SsrMode.Required;
            s.BundlePath = bundle;
        })));
        Assert.DoesNotContain(bundle, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Default_primary_handler_bounds_connection_establishment()
    {
        var harness = new Harness();
        var handler = harness.Services.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(SsrGateway.HttpClientName);
        while (handler is DelegatingHandler delegating) handler = delegating.InnerHandler!;
        Assert.Equal(TimeSpan.FromSeconds(5), Assert.IsType<SocketsHttpHandler>(handler).ConnectTimeout);
    }

    [Fact]
    public async Task Owned_health_probes_use_separate_pools_with_the_mounts_connect_timeout()
    {
        var timeout = TimeSpan.FromSeconds(2);
        var harness = new Harness(o => o.Ssr.UseNodeProcess(), configureServices: services =>
        {
            services.AddInertia("admin", o =>
            {
                o.Ssr.ConnectTimeout = timeout;
                o.Ssr.UseNodeProcess(node => node.BasePort = 13715);
            });
            services.AddInertia("reports", o =>
            {
                o.Ssr.ConnectTimeout = timeout;
                o.Ssr.UseNodeProcess(node => node.BasePort = 13716);
            });
            services.AddInertia("remote", o => o.Ssr.ConnectTimeout = timeout);
            services.AddInertia("disabled", o =>
            {
                o.Ssr.UseNodeProcess(node => node.BasePort = 13717);
                o.Ssr.Mode = SsrMode.Disabled;
            });
        });
        var timeouts = new List<TimeSpan>();
        using var client = new HttpMessageInvoker(SsrHttpTransport.Create(harness.Services, limit =>
        {
            var pool = timeouts.Count;
            timeouts.Add(limit);
            return new FakeHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK, pool.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        }));
        var defaultRender = await PoolAsync(null, false);
        var defaultProbe = await PoolAsync(null, true);
        var adminRender = await PoolAsync("admin", false);
        var adminProbe = await PoolAsync("admin", true);

        Assert.Equal(4, timeouts.Count);
        Assert.NotEqual(defaultRender, defaultProbe);
        Assert.NotEqual(adminRender, adminProbe);
        Assert.Equal(defaultRender, await PoolAsync("disabled", true));
        Assert.Equal(adminRender, await PoolAsync("remote", true));
        Assert.Equal(adminRender, await PoolAsync("reports", false));
        Assert.Equal(adminProbe, await PoolAsync("reports", true));
        Assert.Equal(TimeSpan.FromSeconds(5), timeouts[defaultRender]);
        Assert.Equal(TimeSpan.FromSeconds(5), timeouts[defaultProbe]);
        Assert.Equal(timeout, timeouts[adminRender]);
        Assert.Equal(timeout, timeouts[adminProbe]);

        async Task<int> PoolAsync(string? mount, bool ownedProbe)
        {
            // Route by the typed option, even when a caller uses this path and header itself.
            using var request = new HttpRequestMessage(HttpMethod.Get, "http://127.0.0.1:13714/health");
            request.Headers.ConnectionClose = true;
            if (mount is not null) request.Options.Set(SsrHttpTransport.MountKey, mount);
            if (ownedProbe) request.Options.Set(SsrHttpTransport.OwnedHealthProbeKey, true);
            using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
            return int.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    [Fact]
    public async Task Exclude_paths_match_exactly_or_by_prefix_wildcard()
    {
        var handler = Ok();
        var harness = Create(handler, s =>
        {
            s.ExcludePaths.Add("/login");
            s.ExcludePaths.Add("/admin/*");
        });

        AssertClientRendered(await GetAsync(harness, "/login"));
        AssertClientRendered(await GetAsync(harness, "/admin/users/1"));
        AssertClientRendered(await GetAsync(harness, "/LOGIN"));
        AssertClientRendered(await GetAsync(harness, "/ADMIN/users/1"));
        Assert.Empty(handler.Requests);

        await GetAsync(harness, "/login/other");
        await GetAsync(harness, "/administrator");
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Disabled_makes_no_http_call()
    {
        var handler = Ok();
        AssertClientRendered(await GetAsync(Create(handler, s => s.Mode = SsrMode.Disabled)));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Missing_bundle_skips_ssr_unless_the_dev_server_runs()
    {
        var handler = Ok();
        var harness = Create(handler, s => s.BundlePath = "bootstrap/ssr/missing.mjs");
        AssertClientRendered(await GetAsync(harness));
        Assert.Empty(handler.Requests);

        var dev = Create(handler, s => s.BundlePath = "bootstrap/ssr/missing.mjs", o => o.Vite.DevServerUrl = "http://localhost:5173");
        await GetAsync(dev);
        Assert.Single(handler.Requests);

        var existing = Create(handler, s => s.BundlePath = "app.html");
        await GetAsync(existing);
        Assert.Equal(2, handler.Requests.Count);

        // An absolute path is used as it is, not under the content root.
        var absolute = Create(handler, s => s.BundlePath = Path.Join(Harness.DefaultContentRoot, "app.html"));
        await GetAsync(absolute);
        Assert.Equal(3, handler.Requests.Count);
        var absoluteMissing = Create(handler, s => s.BundlePath = Path.Join(Path.GetTempPath(), "inertia-missing-" + Guid.NewGuid().ToString("N"), "ssr.mjs"));
        AssertClientRendered(await GetAsync(absoluteMissing));
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task Bundle_presence_is_cached_and_a_late_bundle_is_picked_up()
    {
        var handler = Ok();
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var root = Path.Join(Path.GetTempPath(), "inertia-bundle-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.Copy(Path.Join(Harness.DefaultContentRoot, "app.html"), Path.Join(root, "app.html"));
        var harness = new Harness(
            o =>
            {
                o.Ssr.Mode = SsrMode.Preferred;
                o.Ssr.BundlePath = "ssr/ssr.mjs";
            },
            timeProvider: clock,
            contentRoot: root,
            configureServices: s => s.AddHttpClient(SsrGateway.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => handler));

        AssertClientRendered(await GetAsync(harness));
        Directory.CreateDirectory(Path.Join(root, "ssr"));
        File.WriteAllText(Path.Join(root, "ssr", "ssr.mjs"), "");
        AssertClientRendered(await GetAsync(harness)); // the miss is re-checked at most once per second
        Assert.Empty(handler.Requests);

        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Contains("data-server-rendered", await GetAsync(harness), StringComparison.Ordinal);
        Assert.Single(handler.Requests);
        Assert.Equal("http://127.0.0.1:13714/render", handler.Requests[0].Uri.ToString());
    }

    [Theory]
    [InlineData("""{"head":["<title>a</title>","<meta>"],"body":"<div>x</div>"}""", "<title>a</title>\n<meta>", "<div>x</div>")]
    [InlineData("""{"body":"\u003Cp class=\"a\"\u003E\ud83d\ude00 \u00e9\/\n</p>","head":[]}""", "", "<p class=\"a\">😀 é/\n</p>")]
    [InlineData("""{"extra":{"deep":[1,{"x":2}]},"head":[1,null,"<a>",{"x":1},"<b>"],"body":"y"}""", "<a>\n<b>", "y")]
    [InlineData("""{"head":null,"body":"first","body":"last"}""", "", "last")]
    [InlineData(""" { "head" : [ "<title>a \"b\"</title>" , "<meta name=\"x\">" ] , "body" : "<div class=\"a-class-name-longer-than-sixteen\">\u00e9\u4E2D\\\/\t</div>" } """,
        "<title>a \"b\"</title>\n<meta name=\"x\">", "<div class=\"a-class-name-longer-than-sixteen\">é中\\/\t</div>")]
    [InlineData("""{"bo\u0064y":"escaped key","head":[]}""", "", "escaped key")]
    public void Ssr_responses_parse_into_utf8_html(string json, string head, string body)
    {
        using var render = SsrGateway.ParseRender(Encoding.UTF8.GetBytes(json));
        Assert.NotNull(render);
        Assert.Equal(head, Encoding.UTF8.GetString(render.Head.Span));
        Assert.Equal(body, Encoding.UTF8.GetString(render.Body.Span));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("\"body\"")]
    [InlineData("""{"body":"unterminated""")]
    [InlineData("""{"body":"\ud800"}""")]
    [InlineData("{\"body\":\"0123456789abcdef0123\u0001\"}")]
    [InlineData("""{"body":"0123456789abcdef0123\x"}""")]
    [InlineData("""{"body":"0123456789abcdef0123"} trailing""")]
    public void Malformed_ssr_responses_parse_as_null(string json) =>
        Assert.Null(SsrGateway.ParseRender(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void Invalid_utf8_in_an_ssr_response_parses_as_null() =>
        Assert.Null(SsrGateway.ParseRender([.. "{\"body\":\""u8, 0xC3, 0x28, .. "\"}"u8]));

    [Fact]
    public async Task Unknown_length_render_preserves_the_byte_that_fills_the_next_buffer()
    {
        var expected = new string('x', PooledBufferWriter.MaxPooledLength) + "tail";
        var json = "{\"body\":\"" + expected + "\"}";
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new NonSeekableStream(Encoding.UTF8.GetBytes(json))),
        };
        var handler = new FakeHandler((_, _) => Task.FromResult(response));
        var html = await GetAsync(Create(handler));
        Assert.Contains(expected, html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(262144)]
    [InlineData(524297)]
    public async Task Unknown_length_render_checks_the_exact_limit_after_fragmented_tail_reads(int extra)
    {
        var length = PooledBufferWriter.MaxPooledLength + extra;
        var expected = new string('x', length - 21);
        var bytes = Encoding.UTF8.GetBytes("{\"head\":[],\"body\":\"" + expected + "\"}");
        var handler = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new FragmentedRender(bytes)),
        }));
        Assert.Contains(expected, await GetAsync(Create(handler, s => s.MaxResponseBytes = length)), StringComparison.Ordinal);
        var strict = Create(handler, s => { s.Mode = SsrMode.Required; s.MaxResponseBytes = length - 1; });
        var error = await Assert.ThrowsAsync<InertiaSsrException>(() => GetAsync(strict));
        Assert.Equal("response-too-large", error.Type);
    }

    private sealed class FragmentedRender(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, 16381)], cancellationToken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Large_owned_responses_survive_writer_disposal_without_a_second_large_array(bool embedded)
    {
        var length = PooledBufferWriter.MaxPooledLength + 100;
        using var buffer = new PooledBufferWriter(length);
        var span = buffer.GetSpan(length)[..length];
        span.Fill((byte)'x');
        if (embedded) new byte[] { 0, 1, 0, 0, 0 }.CopyTo(span);
        else
        {
            "{\"head\":[],\"body\":\""u8.CopyTo(span);
            "\"}"u8.CopyTo(span[^2..]);
        }
        buffer.Advance(length);
        using var warm = SsrGateway.ParseBufferedRender(buffer);
        var start = GC.GetAllocatedBytesForCurrentThread();
        using var result = SsrGateway.ParseBufferedRender(buffer);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        buffer.Dispose();
        Assert.NotNull(result);
        Assert.InRange(allocated, 0, 1024);
        Assert.Equal(embedded ? 1 : 0, result.Head.Length);
        Assert.Equal(length - (embedded ? 6 : 21), result.Body.Length);
        Assert.False(result.Body.Span.ContainsAnyExcept((byte)'x'));
    }

    [Fact]
    public void Large_buffered_JSON_still_checks_escapes_control_characters_and_utf8()
    {
        using var buffer = new PooledBufferWriter(PooledBufferWriter.MaxPooledLength + 64);
        var span = buffer.GetSpan();
        span.Fill((byte)'x');
        "{\"head\":[],\"body\":\""u8.CopyTo(span);
        "\\n\"}"u8.CopyTo(span[^4..]);
        buffer.Advance(span.Length);
        using var result = SsrGateway.ParseBufferedRender(buffer);
        Assert.Equal((byte)'\n', result!.Body.Span[^1]);
        foreach (var invalid in new byte[] { 0xff, 0, (byte)'"' })
        {
            span[^4] = invalid;
            Assert.Null(SsrGateway.ParseBufferedRender(buffer));
        }
    }

    [Fact]
    public async Task Declared_length_at_the_pool_boundary_still_probes_for_an_extra_byte()
    {
        var limit = PooledBufferWriter.MaxPooledLength;
        var json = "{\"head\":[],\"body\":\"" + new string('x', limit - 21) + "\"}";
        var handler = new FakeHandler((_, _) =>
        {
            var content = new ByteArrayContent(Encoding.UTF8.GetBytes(json + " "));
            content.Headers.ContentLength = limit;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        });
        var harness = Create(handler, s => { s.MaxResponseBytes = limit; s.Mode = SsrMode.Required; });
        await Assert.ThrowsAsync<InertiaSsrException>(() => GetAsync(harness));
    }

    [Fact]
    public void An_embedded_head_and_body_object_is_read_as_html()
    {
        byte[] output = [0, 7, 0, 0, 0, .. "<a>\n<b><p>é</p>"u8];
        using var render = SsrGateway.ParseEmbeddedRender(output);
        Assert.NotNull(render);
        Assert.Equal("<a>\n<b>", Encoding.UTF8.GetString(render.Head.Span));
        Assert.Equal("<p>é</p>", Encoding.UTF8.GetString(render.Body.Span));
        using var json = SsrGateway.ParseEmbeddedRender("{\"head\":[\"<a>\"],\"body\":\"b\"}"u8);
        Assert.Equal("b", Encoding.UTF8.GetString(json!.Body.Span));
    }

    [Fact]
    public async Task An_ssr_server_may_answer_with_the_html_framing()
    {
        byte[] output = [0, 18, 0, 0, 0, .. "<title>SSR</title><div id=\"app\"><h1>Hi é</h1></div>"u8];
        var handler = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(output) }));
        var html = await GetAsync(Create(handler));
        Assert.Contains("<title>SSR</title>", html, StringComparison.Ordinal);
        Assert.Contains("<div id=\"app\"><h1>Hi é</h1></div>", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(new byte[] { 0, 1, 0, 0, 0, 0xC3, 0xA9 })]
    [InlineData(new byte[] { 0 })]
    [InlineData(new byte[] { 0, 9, 0, 0, 0, 0x61 })]
    [InlineData(new byte[] { 0, 0, 0, 0, 0, 0xC3, 0x28 })]
    public void A_malformed_embedded_head_and_body_object_is_not_a_render(byte[] output) =>
        Assert.Null(SsrGateway.ParseEmbeddedRender(output));

    [Fact]
    public async Task Inertia_json_requests_never_call_ssr()
    {
        var handler = Ok();
        var body = await GetAsync(Create(handler), inertia: true);

        Assert.Empty(handler.Requests);
        Assert.Equal("Home", (string?)Harness.ParsePage(body)["component"]);
    }
}
