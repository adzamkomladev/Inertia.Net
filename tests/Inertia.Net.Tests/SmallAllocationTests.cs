using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Inertia.Net.Tests;

public sealed class SmallAllocationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_preceding_loader_can_invalidate_a_planned_cache_hit(bool byTag)
    {
        var harness = new Harness();
        var loads = 0;
        InertiaProp Cached() => Inertia.Prop(_ => ValueTask.FromResult(++loads)).Parallel()
            .Cache("ordered", TimeSpan.FromMinutes(1), tags: ["ordered-tag"]);
        await harness.PageAsync(new InertiaProps { ["value"] = Cached() });
        var cache = harness.Services.GetRequiredService<IInertiaCache>();
        var page = await harness.PageAsync(new InertiaProps
        {
            ["invalidate"] = Inertia.Prop(async cancellationToken =>
            {
                if (byTag) await cache.RemoveByTagAsync("ordered-tag", cancellationToken);
                else await cache.RemovePropAsync("ordered", cancellationToken);
                return true;
            }),
            ["value"] = Cached(),
        });
        Assert.Equal(2, (int?)page["props"]!["value"]);
        Assert.Equal(2, loads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Converter_instances_of_the_same_type_keep_their_configuration_and_dotted_member_values(bool generated)
    {
        var harness = Create(generated);
        for (var index = 0; index < 2; index++)
        {
            var page = await harness.PageAsync(new ConfiguredConverterPage { Value = $"value{index}" });
            Assert.Equal($"first:value{index}", (string?)page["props"]!["first"]);
            Assert.Equal($"second:value{index}", (string?)page["props"]!["second"]);
            Assert.Equal($"dot:value{index}", (string?)page["props"]!["nested"]!["converted"]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Member_serializers_control_array_filtering_and_dotted_parent_replacement(bool generated)
    {
        var harness = Create(generated);
        var page = await harness.PageAsync(new ConverterShapePage());
        JsonAssert.Equal("""{"child":9}""", page["props"]!["container"]);
        var partial = await harness.PageAsync(new ConverterShapePage(), context => context.AsPartial("converted.0,numbers.0", "converted.1,numbers.1"));
        Assert.Equal("converted array", (string?)partial["props"]!["converted"]);
        JsonAssert.Missing(partial["props"], "numbers");
    }

    [Fact]
    public void A_complete_page_vary_does_not_allocate_or_change_its_format()
    {
        IHeaderDictionary headers = new HeaderDictionary();
        var original = "Accept-Encoding, " + InertiaHeaders.PageVary.ToLowerInvariant();
        headers.Vary = original;
        InertiaHeaders.AppendPageVary(headers);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) InertiaHeaders.AppendPageVary(headers);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(original, headers.Vary);
    }

    [Fact]
    public void Adding_page_vary_to_a_response_without_vary_allocates_nothing()
    {
        IHeaderDictionary headers = new HeaderDictionary { ["X-Other"] = "1" };
        InertiaHeaders.AppendPageVary(headers);
        headers.Remove(HeaderNames.Vary);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            InertiaHeaders.AppendPageVary(headers);
            headers.Remove(HeaderNames.Vary);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        InertiaHeaders.AppendPageVary(headers);
        Assert.Equal(InertiaHeaders.PageVary, headers.Vary);
    }

    [Theory]
    [InlineData("default")]
    [InlineData("converters")]
    [InlineData("strings")]
    public async Task Primitive_props_keep_their_bytes_with_converters_and_number_handling(string setup)
    {
        var harness = new Harness(configureServices: services => services.PostConfigure<HttpJsonOptions>(options =>
        {
            if (setup == "converters")
            {
                options.SerializerOptions.Converters.Add(new ConfiguredStringConverter("c:"));
                options.SerializerOptions.Converters.Add(new OffsetIntConverter());
            }

            if (setup == "strings") options.SerializerOptions.NumberHandling = JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString;
        }));
        var values = new Dictionary<string, object?>
        {
            ["text"] = "</script> \"q\" \\ Zoë 日本語 🚀 \u2028 <b>&",
            ["empty"] = "",
            ["min"] = int.MinValue,
            ["max"] = int.MaxValue,
            ["long"] = long.MinValue,
            ["yes"] = true,
            ["no"] = false,
            ["nested"] = new Dictionary<string, object?> { ["n"] = 7, ["s"] = "x", ["l"] = 1L << 40 },
            ["array"] = new object?[] { 1, "two", false, 3L },
        };
        var props = new InertiaProps();
        foreach (var (key, value) in values) props[key] = value;
        props["lazy"] = Inertia.Prop(() => 42);
        props["lazyText"] = Inertia.Prop(() => "<lazy>");

        var body = await Harness.ExecuteAsync(harness.Context().AsInertia(), Inertia.Render("Page", props));
        Assert.Equal(ExpectedPrimitivePages[setup], body);
        if (setup == "converters") Assert.Contains("\"max\":-2147483648", body, StringComparison.Ordinal);
        if (setup == "strings") Assert.Contains("\"max\":\"2147483647\"", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Primitive_props_keep_the_serializer_depth_limit(int depth)
    {
        var harness = new Harness(configureServices: services => services.PostConfigure<HttpJsonOptions>(options => options.SerializerOptions.MaxDepth = 5));
        async Task<Type?> Fails(object leaf)
        {
            object value = leaf;
            for (var i = 0; i < depth; i++) value = new InertiaProps { ["n"] = value };
            try
            {
                await Harness.ExecuteAsync(harness.Context().AsInertia(), Inertia.Render("Page", new InertiaProps { ["root"] = value }));
                return null;
            }
            catch (Exception ex)
            {
                return ex.GetType();
            }
        }

        // decimal always goes through the serializer: it is the reference for every primitive the writer writes directly.
        var expected = await Fails(1.5m);
        Assert.Equal(expected, await Fails(1));
        Assert.Equal(expected, await Fails(1L));
        Assert.Equal(expected, await Fails("text"));
        Assert.Equal(expected, await Fails(true));
    }

    // Recorded before primitives were written directly: the bytes must not change.
    private static readonly Dictionary<string, string> ExpectedPrimitivePages = new()
    {
        ["default"] = """
            {"component":"Page","props":{"errors":{},"text":"</script> \"q\" \\ Zoë 日本語 \uD83D\uDE80 \u2028 <b>&","empty":"","min":-2147483648,"max":2147483647,"long":-9223372036854775808,"yes":true,"no":false,"nested":{"n":7,"s":"x","l":1099511627776},"array":[1,"two",false,3],"lazy":42,"lazyText":"<lazy>"},"url":"/","version":"","sharedProps":["errors"]}
            """,
        ["converters"] = """
            {"component":"Page","props":{"errors":{},"text":"c:</script> \"q\" \\ Zoë 日本語 \uD83D\uDE80 \u2028 <b>&","empty":"c:","min":-2147483647,"max":-2147483648,"long":-9223372036854775808,"yes":true,"no":false,"nested":{"n":8,"s":"c:x","l":1099511627776},"array":[2,"c:two",false,3],"lazy":43,"lazyText":"c:<lazy>"},"url":"/","version":"","sharedProps":["errors"]}
            """,
        ["strings"] = """
            {"component":"Page","props":{"errors":{},"text":"</script> \"q\" \\ Zoë 日本語 \uD83D\uDE80 \u2028 <b>&","empty":"","min":"-2147483648","max":"2147483647","long":"-9223372036854775808","yes":true,"no":false,"nested":{"n":"7","s":"x","l":"1099511627776"},"array":["1","two",false,"3"],"lazy":"42","lazyText":"<lazy>"},"url":"/","version":"","sharedProps":["errors"]}
            """,
    };

    private static Harness Create(bool generated) => new(configureServices: services => services.PostConfigure<HttpJsonOptions>(options =>
    {
        IJsonTypeInfoResolver resolver = generated ? SmallAllocationTestContext.Default : new DefaultJsonTypeInfoResolver();
        options.SerializerOptions.TypeInfoResolver = resolver.WithAddedModifier(info =>
        {
            if (info.Type != typeof(ConfiguredConverterPage)) return;
            foreach (var property in info.Properties)
            {
                var prefix = property.Name switch { "first" => "first:", "second" => "second:", "nested.converted" => "dot:", _ => null };
                if (prefix is not null) property.CustomConverter = new ConfiguredStringConverter(prefix);
            }
        });
    }));
}

public sealed class ConfiguredConverterPage
{
    public string Value { get; init; } = "value";
    public string First => Value;
    public string Second => Value;
    [JsonPropertyName("nested.converted")] public string Dotted => Value;
    public InertiaProp Extra { get; } = Inertia.Always(1);
}

public sealed class ConfiguredStringConverter(string prefix) : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetString();
    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(prefix + value);
}

public sealed class ConverterShapePage
{
    [JsonConverter(typeof(ArrayShapeConverter))] public int[] Converted { get; } = [1, 2];
    [JsonNumberHandling(JsonNumberHandling.WriteAsString)] public int[] Numbers { get; } = [1, 2];
    [JsonConverter(typeof(DictionaryShapeConverter))] public Dictionary<string, object?> Container { get; } = new() { ["original"] = 1 };
    [JsonExtensionData] public Dictionary<string, object?> Extensions { get; } = new() { ["container.child"] = 9 };
    public InertiaProp Extra { get; } = Inertia.Always(1);
}

public sealed class ArrayShapeConverter : JsonConverter<int[]>
{
    public override int[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();
    public override void Write(Utf8JsonWriter writer, int[] value, JsonSerializerOptions options) => writer.WriteStringValue("converted array");
}

public sealed class DictionaryShapeConverter : JsonConverter<Dictionary<string, object?>>
{
    public override Dictionary<string, object?> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();
    public override void Write(Utf8JsonWriter writer, Dictionary<string, object?> value, JsonSerializerOptions options) => writer.WriteStringValue("converted dictionary");
}

[JsonSerializable(typeof(ConfiguredConverterPage))]
[JsonSerializable(typeof(ConverterShapePage))]
internal sealed partial class SmallAllocationTestContext : JsonSerializerContext;

public sealed class OffsetIntConverter : JsonConverter<int>
{
    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetInt32() - 1;
    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(unchecked(value + 1));
}
