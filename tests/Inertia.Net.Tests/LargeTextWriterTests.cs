using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.Tests;

public sealed class LargeTextWriterTests
{
    [Theory]
    [InlineData(256)]
    [InlineData(350)]
    [InlineData(512)]
    [InlineData(1024)]
    public async Task Segments_and_page_strings_match_one_contiguous_write(int kib)
    {
        var chars = new string('a', kib * 1024).ToCharArray();
        "🌎</script>\"'&\\\né漢".CopyTo(chars.AsSpan(16 * 1024 - 1));
        chars[32 * 1024 - 1] = '\ud800';
        chars[^1] = '\udc00';
        var value = new string(chars);
        foreach (var compact in new[] { false, true })
        {
            var harness = new Harness(o =>
            {
                o.CompactHtmlPageJson = compact;
                o.SegmentLargeStrings = true;
            }, configureServices: services =>
                services.ConfigureHttpJsonOptions(o =>
                {
                    o.SerializerOptions.Encoder = compact
                        ? JavaScriptEncoder.Create(UnicodeRanges.BasicLatin, UnicodeRanges.Latin1Supplement)
                        : JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
                    o.SerializerOptions.WriteIndented = compact;
                }));
            var owner = harness.Services.GetRequiredService<InertiaPageWriter>();
            foreach (var html in new[] { false, true })
            {
                var options = html ? owner.HtmlPageWriterOptions : owner.JsonWriterOptions;
                using var expected = new PooledBufferWriter();
                using var trial = new PooledBufferWriter();
                using (var writer = new Utf8JsonWriter(expected, options)) writer.WriteStringValue(value);
                using (var writer = new Utf8JsonWriter(trial, options)) PropsWriter.WriteLargeText(writer, value);
                Assert.True(expected.WrittenMemory.Span.SequenceEqual(trial.WrittenMemory.Span));
                if (kib < 1024) Assert.False(trial.RequestedSpaceBeyondPool);
                if (html) expected.EscapeHtmlScriptData();
                var context = harness.Context();
                var props = new InertiaProps { ["text"] = value, ["after"] = true };
                using var page = await owner.WritePageAsync(context, "Text", props, default, html);
                if (kib is 350 or 512) Assert.False(page.RequestedSpaceBeyondPool);
                Assert.True(page.WrittenMemory.Span.IndexOf(expected.WrittenMemory.Span) >= 0);
                using var parsed = JsonDocument.Parse(page.WrittenMemory);
                Assert.True(parsed.RootElement.GetProperty("props").GetProperty("after").GetBoolean());
            }
        }
    }

    [Fact]
    public async Task Segmentation_accepts_a_distinct_instance_of_the_builtin_string_converter()
    {
        // Model concurrent first use of JsonMetadataServices without relying on thread timing.
        var builtin = System.Text.Json.Serialization.Metadata.JsonMetadataServices.StringConverter;
        var other = (JsonConverter<string>)Activator.CreateInstance(builtin.GetType(), nonPublic: true)!;
        var harness = new Harness(o => o.SegmentLargeStrings = true, configureServices: services =>
            services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(other)));
        var owner = harness.Services.GetRequiredService<InertiaPageWriter>();
        var props = new InertiaProps { ["text"] = new string('a', 512 * 1024) };
        using var page = await owner.WritePageAsync(harness.Context(), "Text", props, default, htmlSafe: false);
        Assert.False(page.RequestedSpaceBeyondPool);
    }

    [Fact]
    public async Task Large_strings_keep_the_registered_string_converter()
    {
        var harness = new Harness(o => o.SegmentLargeStrings = true, configureServices: services => services.ConfigureHttpJsonOptions(o =>
            o.SerializerOptions.Converters.Add(new LengthConverter())));
        var props = new InertiaProps { ["text"] = new string('x', 512 * 1024) };
        var page = await harness.PageAsync(props, c => c.AsInertia());
        Assert.Equal(512 * 1024, (int?)page["props"]!["text"]);
    }

    private sealed class LengthConverter : JsonConverter<string>
    {
        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteNumberValue(value.Length);
    }

    [Fact]
    public async Task Pending_large_responses_keep_their_own_bytes()
    {
        var harness = new Harness(o => o.SegmentLargeStrings = true);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bodies = Enumerable.Range(0, 4).Select(_ => new PausedBody(release.Task)).ToArray();
        var writes = bodies.Select(async (body, i) =>
        {
            var context = harness.Context().AsInertia();
            context.Response.Body = body;
            var value = new string((char)('a' + i), 512 * 1024);
            await Inertia.Render("Text", new InertiaProps { ["text"] = value }).ExecuteAsync(context);
            Assert.Contains(value, Encoding.UTF8.GetString(body.ToArray()), StringComparison.Ordinal);
        }).ToArray();
        try
        {
            await Task.WhenAll(bodies.Select(b => b.Started.Task)).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }
        finally
        {
            release.TrySetResult();
            await Task.WhenAll(writes);
        }
    }

    private sealed class PausedBody(Task release) : MemoryStream
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            await release.WaitAsync(cancellationToken);
            await base.WriteAsync(buffer, cancellationToken);
        }
    }
}
