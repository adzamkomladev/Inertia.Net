using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.Tests;

public sealed class CompressedOutputPolicyTests
{
    [Fact]
    public async Task Remembered_and_unremembered_accept_encodings_negotiate_the_same_representation()
    {
        var harness = new Harness(configureServices: s => s.AddResponseCompression());
        var policy = new CompressedInertiaOutputPolicy();
        async Task<string> Negotiate(string? accept, bool https = false, bool json = true)
        {
            var context = harness.Context();
            context.Request.IsHttps = https;
            if (accept is not null) context.Request.Headers.AcceptEncoding = accept;
            if (json) context.Request.Headers[InertiaHeaders.Inertia] = "true";
            var output = new OutputCacheContext { HttpContext = context, AllowCacheLookup = true, AllowCacheStorage = true };
            await policy.CacheRequestAsync(output, TestContext.Current.CancellationToken);
            Assert.Null(context.Response.ContentType);
            return output.CacheVaryByRules.VaryByValues[CompressedInertiaOutputPolicy.EncodingKey];
        }

        // Beyond the remembered values (64), the rest negotiate each time with the same answers.
        for (var round = 0; round < 2; round++)
        {
            for (var i = 0; i < 100; i++)
            {
                Assert.Equal("gzip", await Negotiate($"gzip, x-unknown-{i}"));
                Assert.Equal("br", await Negotiate($"gzip;q=0.5, br, x-{i}"));
            }

            Assert.Equal("identity", await Negotiate(null));
            Assert.Equal("identity", await Negotiate("identity"));
            // HTTPS compression is off by default; HTML and JSON pages are both compressible.
            Assert.Equal("identity", await Negotiate("gzip", https: true));
            Assert.Equal("gzip", await Negotiate("gzip", json: false));
        }
    }
}
