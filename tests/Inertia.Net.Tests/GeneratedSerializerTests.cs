using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.Tests;

/// <summary>
/// Values that cannot hold props go through the app's generated context when that writes the same output, and through Inertia's own
/// options otherwise.
/// </summary>
public sealed class GeneratedSerializerTests
{
    private static readonly WebRow[] Rows =
    [
        new(1, "</script><script>alert(1)</script><!--", "\u00e9 \u00fc \u2028 \u2029 +`'\"&", WebStatus.Open, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc)),
        new(2, null, "plain", WebStatus.Closed, default),
    ];

    // Registered after the harness's own context, so this one is first in the chain.
    private static Harness Create(Action<JsonOptions>? configure = null) => new(configureServices: services =>
        services.PostConfigure<JsonOptions>(o =>
        {
            o.SerializerOptions.TypeInfoResolverChain.Insert(0, WebTestContext.Default);
            configure?.Invoke(o);
        }));

    private static (JsonSerializerOptions Options, bool ContainsProps) Entry(Harness harness, Type type)
    {
        var (info, containsProps) = harness.Services.GetRequiredService<InertiaPageWriter>().TypeEntry(type);
        return (info.Options, containsProps);
    }

    private static async Task<string> RenderAsync(Harness harness, bool inertia)
    {
        var context = harness.Context("/rows");
        if (inertia) context.AsInertia();
        return await Harness.ExecuteAsync(context, Inertia.Render("Rows", new InertiaProps { ["rows"] = Rows, ["one"] = Rows[0] }));
    }

    [Fact]
    public void A_matching_first_context_serializes_values_without_props()
    {
        var harness = Create();
        Assert.Same(WebTestContext.Default.Options, Entry(harness, typeof(WebRow[])).Options);
        Assert.Same(WebTestContext.Default.Options, Entry(harness, typeof(WebRow)).Options);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Output_is_byte_identical_to_inertias_own_options(bool inertia)
    {
        var fast = await RenderAsync(Create(), inertia);
        // An unused converter is enough to make the context incompatible, so this harness writes through Inertia's options.
        var slow = Create(o => o.SerializerOptions.Converters.Add(new UnusedConverter()));
        Assert.NotSame(WebTestContext.Default.Options, Entry(slow, typeof(WebRow[])).Options);
        Assert.Equal(await RenderAsync(slow, inertia), fast);
        if (!inertia) Assert.DoesNotContain("</script><script>", fast, StringComparison.Ordinal); // JSON responses use the app's encoder
    }

    [Fact]
    public void A_context_with_other_settings_is_not_used()
    {
        var harness = Create(o => o.SerializerOptions.PropertyNamingPolicy = null);
        Assert.NotSame(WebTestContext.Default.Options, Entry(harness, typeof(WebRow)).Options);
    }

    [Fact]
    public void A_context_that_is_not_first_is_not_used()
    {
        var harness = Create(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()));
        Assert.NotSame(WebTestContext.Default.Options, Entry(harness, typeof(WebRow)).Options);
    }

    [Fact]
    public async Task A_context_after_the_problem_details_context_is_used()
    {
        // AddProblemDetails() (and AddValidation(), AddInertiaErrorPages()) inserts ASP.NET Core's own context ahead of the app's.
        var harness = new Harness(configureServices: services =>
        {
            services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, WebTestContext.Default));
            services.AddProblemDetails();
        });
        Assert.Same(WebTestContext.Default.Options, Entry(harness, typeof(WebRow[])).Options);
        Assert.Equal(await RenderAsync(Create(o => o.SerializerOptions.Converters.Add(new UnusedConverter())), inertia: true),
            await RenderAsync(harness, inertia: true));
    }

    [Fact]
    public void A_context_whose_options_differ_only_in_reading_is_used()
    {
        // A camelCase policy alone leaves NumberHandling strict, where the Web options allow reading numbers from strings.
        var harness = Create(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, CamelTestContext.Default));
        Assert.Same(CamelTestContext.Default.Options, Entry(harness, typeof(CamelRow)).Options);
    }

    [Fact]
    public void A_type_an_earlier_context_knows_is_not_taken_from_a_later_one()
    {
        // The earlier context writes other names (no naming policy), and it supplies the type in the app's chain.
        var harness = Create(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, PlainTestContext.Default));
        Assert.NotSame(WebTestContext.Default.Options, Entry(harness, typeof(WebRow[])).Options);
        Assert.NotSame(PlainTestContext.Default.Options, Entry(harness, typeof(WebRow[])).Options);
    }

    [Fact]
    public void Types_with_names_the_encoders_write_differently_are_not_used()
    {
        var harness = Create();
        Assert.NotSame(WebTestContext.Default.Options, Entry(harness, typeof(OddName)).Options);
        Assert.NotSame(WebTestContext.Default.Options, Entry(harness, typeof(OddName[])).Options);
    }

    [Fact]
    public async Task Preserving_big_integers_turns_it_off_for_types_that_can_hold_them()
    {
        static Harness Preserving(Action<JsonOptions>? configure = null) => new(o => o.PreserveBigIntegers = true, configureServices: services =>
            services.PostConfigure<JsonOptions>(o =>
            {
                o.SerializerOptions.TypeInfoResolverChain.Insert(0, WebTestContext.Default);
                configure?.Invoke(o);
            }));
        var harness = Preserving();
        Assert.NotSame(WebTestContext.Default.Options, Entry(harness, typeof(BigRow[])).Options);
        Assert.Same(WebTestContext.Default.Options, Entry(harness, typeof(WebRow[])).Options);

        var slow = Preserving(o => o.SerializerOptions.Converters.Add(new UnusedConverter()));
        Assert.NotSame(WebTestContext.Default.Options, Entry(slow, typeof(WebRow[])).Options);
        var props = new InertiaProps { ["rows"] = Rows, ["big"] = new[] { new BigRow(9007199254740993L, [1L << 60]) } };
        foreach (var inertia in new[] { false, true })
        {
            async Task<string> Render(Harness h)
            {
                var context = h.Context("/rows");
                if (inertia) context.AsInertia();
                return await Harness.ExecuteAsync(context, Inertia.Render("Rows", props));
            }

            var fast = await Render(harness);
            Assert.Contains("9007199254740993", fast, StringComparison.Ordinal);
            Assert.Equal(await Render(slow), fast);
        }
    }

    private sealed class UnusedConverter : JsonConverter<Guid>
    {
        public override Guid Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, Guid value, JsonSerializerOptions options) => throw new NotSupportedException();
    }
}

public enum WebStatus { Open, Closed }

public sealed record WebRow(int Id, string? Title, string Text, WebStatus Status, DateTime At);

public sealed record BigRow(long Id, List<long> Values);

public sealed record OddName([property: JsonPropertyName("a/b")] int Value);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(WebRow[]))]
[JsonSerializable(typeof(OddName[]))]
[JsonSerializable(typeof(BigRow[]))]
internal sealed partial class WebTestContext : JsonSerializerContext;

public sealed record CamelRow(int Id, string Name);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(CamelRow))]
internal sealed partial class CamelTestContext : JsonSerializerContext;

[JsonSerializable(typeof(WebRow[]))]
internal sealed partial class PlainTestContext : JsonSerializerContext;
