using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;
using Inertia.Net.Mvc;

namespace Inertia.Net.IntegrationTests;

/// <summary>An MVC form over the body size limit fails model binding with the server's 413 inside, and gets the upload error.</summary>
public sealed class MvcTooLargeTests
{
    [Fact]
    public async Task A_form_too_large_for_model_binding_redirects_back_with_the_upload_error()
    {
        await using var app = await ConformanceApp.StartAsync<Host>();
        var client = app.CreateClient();

        var response = await client.InertiaAsync(HttpMethod.Post, "/mvc-too-large", configure: r => r.Content = new FormUrlEncodedContent([new("name", new string('x', 64))]));
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var next = await (await client.InertiaGetAsync("/razor/signup")).PageAsync();
        Assert.Equal("The upload is too large.", (string?)next["props"]!["errors"]!["upload"] ?? next["props"]!["errors"]!.ToJsonString());
    }

    public sealed class Host : IConformanceHost
    {
        public static void ConfigureServices(IServiceCollection services) =>
            services.AddRazorPages(o => o.Conventions.ConfigureFilter(new IgnoreAntiforgeryTokenAttribute())).AddInertiaMvc();

        public static void MapRoutes(WebApplication app)
        {
            // TestServer does not enforce body size limits: fail the read the way Kestrel does past MaxRequestBodySize.
            app.Use((context, next) =>
            {
                if (context.Request.Path == "/mvc-too-large") context.Request.Body = new Limited(context.Request.Body, 16);
                return next(context);
            });
            app.MapControllers();
            app.MapRazorPages();
        }
    }

    private sealed class Limited(Stream inner, long limit) : Stream
    {
        private long _read;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _read; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => Count(await inner.ReadAsync(buffer, cancellationToken));
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private int Count(int read) => (_read += read) > limit
            ? throw new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge) : read;
    }
}

[ApiExplorerSettings(IgnoreApi = true)]
public sealed class MvcTooLargeController : Controller
{
    [IgnoreAntiforgeryToken]
    [HttpPost("/mvc-too-large")]
    public IResult Post([FromForm] string? name) => Inertia.Render("Done", new InertiaProps { ["name"] = name });
}
