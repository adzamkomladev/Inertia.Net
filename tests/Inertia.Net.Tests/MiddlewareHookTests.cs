using System.Buffers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Inertia.Net.Tests;

public sealed class MiddlewareHookTests
{
    private static async Task<HttpContext> RunAsync(Harness harness, HttpContext context, RequestDelegate handler)
    {
        var app = new ApplicationBuilder(harness.Services);
        app.UseInertia();
        app.Run(handler);
        await app.Build()(context);
        return context;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Only_inertia_requests_wrap_the_response_body_and_the_features_are_restored(bool inertia)
    {
        var harness = new Harness();
        var context = harness.Context();
        if (inertia) context.AsInertia();
        var original = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>();
        var outer = new ResponseWriteTracker(original!);
        context.Features.Set(outer);
        Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature? seenBody = null;
        ResponseWriteTracker? seenTracker = null;
        await RunAsync(harness, context, c =>
        {
            seenBody = c.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>();
            seenTracker = c.Features.Get<ResponseWriteTracker>();
            return c.Response.WriteAsync("ok");
        });

        if (inertia)
        {
            Assert.IsType<ResponseWriteTracker>(seenBody);
            Assert.Same(seenBody, seenTracker);
            Assert.NotSame(outer, seenTracker);
        }
        else
        {
            Assert.Same(original, seenBody);
            Assert.Same(outer, seenTracker);
        }

        Assert.Same(original, context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>());
        Assert.Same(outer, context.Features.Get<ResponseWriteTracker>());
    }

    [Fact]
    public async Task OnVersionChange_runs_after_the_409_is_prepared_and_can_change_it()
    {
        string? seen = null;
        var harness = new Harness(o => o.OnVersionChange = context =>
        {
            seen = context.Response.Headers[InertiaHeaders.Location];
            context.Response.Headers["X-Stale"] = "1";
            return Task.CompletedTask;
        });
        var handled = false;
        var context = await RunAsync(harness, harness.Context("/users?page=2").AsInertia().WithHeader(InertiaHeaders.Version, "stale"),
            _ => { handled = true; return Task.CompletedTask; });

        Assert.False(handled);
        Assert.Equal(409, context.Response.StatusCode);
        Assert.Equal("/users?page=2", seen);
        Assert.Equal("1", context.Response.Headers["X-Stale"]);
    }

    [Fact]
    public async Task OnEmptyResponse_replaces_the_redirect_back()
    {
        var harness = new Harness(o => o.OnEmptyResponse = context =>
        {
            context.Response.StatusCode = StatusCodes.Status303SeeOther;
            context.Response.Headers.Location = "/elsewhere";
            return Task.CompletedTask;
        });
        var context = await RunAsync(harness, harness.Context("/submit", "POST").AsInertia(), _ => Task.CompletedTask);

        Assert.Equal(303, context.Response.StatusCode);
        Assert.Equal("/elsewhere", context.Response.Headers.Location);
    }

    [Fact]
    public async Task Without_OnEmptyResponse_an_empty_response_redirects_back()
    {
        var harness = new Harness();
        var context = await RunAsync(harness, harness.Context("/submit", "POST").AsInertia(), _ => Task.CompletedTask);

        Assert.Equal(302, context.Response.StatusCode);
        Assert.Equal("/", context.Response.Headers.Location);
    }

    [Fact]
    public async Task Too_large_inertia_form_is_redirected_back_with_an_error()
    {
        var harness = new Harness();
        var context = harness.Context("/upload", "POST").AsInertia();
        await RunAsync(harness, context, c => { c.Response.StatusCode = StatusCodes.Status413PayloadTooLarge; return Task.CompletedTask; });

        Assert.Equal(302, context.Response.StatusCode);
        Assert.Equal(["The upload is too large."], context.Inertia().Errors!["default"]["upload"]);
    }

    [Fact]
    public async Task Too_large_exception_from_a_use_http_request_becomes_a_422()
    {
        var harness = new Harness(o => o.RequestTooLargeErrorKey = "file");
        var context = harness.Context("/upload", "POST").WithHeader("X-Requested-With", "XMLHttpRequest");
        await RunAsync(harness, context, _ => throw new BadHttpRequestException("too large", StatusCodes.Status413PayloadTooLarge));
        await context.Response.BodyWriter.FlushAsync(TestContext.Current.CancellationToken);

        Assert.Equal(422, context.Response.StatusCode);
        Assert.Contains("\"file\":[\"The upload is too large.\"]", Harness.Body(context), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Too_large_exception_after_unflushed_writes_replaces_them()
    {
        var harness = new Harness();
        var context = harness.Context("/upload", "POST").AsInertia();
        await RunAsync(harness, context, c =>
        {
            c.Response.BodyWriter.Write("partial"u8);
            throw new BadHttpRequestException("too large", StatusCodes.Status413PayloadTooLarge);
        });
        await context.Response.BodyWriter.FlushAsync(TestContext.Current.CancellationToken);

        Assert.Equal(302, context.Response.StatusCode);
        Assert.DoesNotContain("partial", Harness.Body(context), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Too_large_is_left_alone_when_turned_off_or_for_ordinary_requests()
    {
        var off = new Harness(o => o.RequestTooLargeErrorKey = null);
        var a = await RunAsync(off, off.Context("/upload", "POST").AsInertia(), c => { c.Response.StatusCode = 413; return Task.CompletedTask; });
        Assert.Equal(413, a.Response.StatusCode);

        var on = new Harness();
        var b = await RunAsync(on, on.Context("/upload", "POST"), c => { c.Response.StatusCode = 413; return Task.CompletedTask; });
        Assert.Equal(413, b.Response.StatusCode);
    }

    [Fact]
    public async Task Too_large_precognition_request_gets_a_precognitive_422_even_after_a_zero_length()
    {
        var harness = new Harness();
        var context = harness.Context("/upload", "POST").WithHeader("Precognition", "true").WithHeader("Precognition-Validate-Only", "name");
        await RunAsync(harness, context, c => { c.Response.StatusCode = 413; c.Response.ContentLength = 0; return Task.CompletedTask; });
        await context.Response.BodyWriter.FlushAsync(TestContext.Current.CancellationToken);

        Assert.Equal(422, context.Response.StatusCode);
        Assert.Equal("true", context.Response.Headers["Precognition"]);
        Assert.Null(context.Response.ContentLength);
        Assert.Contains("\"upload\"", Harness.Body(context), StringComparison.Ordinal);
    }

    [Fact]
    public void Body_is_sliced_only_when_nothing_fallible_follows_it()
    {
        Assert.True(RootTemplate.Parse("<head>@inertiaHead</head><body>@inertia @vite(\"a\")</body>", "a").SliceableBody);
        Assert.False(RootTemplate.Parse("<body>@inertia</body>@viewData(\"x\")", "b").SliceableBody);
        Assert.True(RootTemplate.Parse("@viewData(\"x\")<body>@inertia</body>", "c").SliceableBody);
    }
}

