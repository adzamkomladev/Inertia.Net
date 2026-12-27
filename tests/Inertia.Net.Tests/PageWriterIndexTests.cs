using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Inertia.Net.Tests;

/// <summary>
/// Long "only" lists (indexed by top-level segment), the cached sharedProps list and the direct write of an empty errors prop:
/// the bytes must be the same as the plain evaluation of the same request.
/// </summary>
public sealed class PageWriterIndexTests
{
    // PropsWriter.OnlyIndexMinimum: the fewest selectors that are indexed.
    private const int IndexMinimum = 4;

    private static Harness SharedHarness() =>
        new(o => o.Share("shared", 1).Share("over", "shared value").Share("flag", Inertia.Always("shared always")));

    private static InertiaProps PageProps() => new()
    {
        ["a"] = new InertiaProps { ["x"] = Inertia.Always(1), ["y"] = 2 },
        ["plain"] = new Dictionary<string, object?> { ["x"] = 1 },
        ["b"] = 3,
        ["c"] = new Dictionary<string, object?> { ["d"] = 4, ["e"] = 5 },
        ["c.f"] = 6,
        ["over"] = "page value",
        ["flag"] = "page flag",
        ["lazy"] = Inertia.Prop(() => 7),
        ["always"] = Inertia.Always(8),
        ["notice"] = Inertia.Always("original"),
        ["notice.text"] = "replacement",
        ["par1"] = Inertia.Prop(async ct => { await Task.Yield(); ct.ThrowIfCancellationRequested(); return 9; }).Parallel(),
        ["par2"] = Inertia.Prop(async ct => { await Task.Delay(1, ct); return 10; }).Parallel(),
        ["dot.top"] = 11,
        ["num"] = 12,
        ["flagged"] = true,
        ["text"] = "t<>é",
    };

    private static async Task<string> PartialPageAsync(Harness harness, string[] only, string component = "TestComponent")
    {
        var page = await harness.PageAsync(PageProps(), c => c.AsPartial(string.Join(',', only), component: component), component);
        return page.ToJsonString();
    }

    // Selectors that stay below the index threshold; padded they are indexed, and the padding names nothing.
    public static TheoryData<string[]> Cores() => new()
    {
        new[] { "b" },
        new[] { "b", "b", "b" },
        new[] { "b", "c.d" },
        new[] { "c.d", "c.f", "missing" },
        new[] { "a.x", "plain", "par1" },
        new[] { "par1", "par2", "dot.top" },
        new[] { "over", "flag", "lazy" },
        new[] { "always", "notice", "a.x" },
        new[] { "notice.text" },
        new[] { "shared" },
        new[] { "missing" },
        new[] { "c.zzz", "a.q", "plain.x" },
        new[] { "num", "flagged", "text" },
        new[] { "c" },
        new[] { "c.f" },
    };

    [Theory]
    [MemberData(nameof(Cores))]
    [Trait("Area", "OnlyIndex")]
    public async Task An_indexed_only_list_selects_what_the_same_selectors_alone_select(string[] core)
    {
        var harness = SharedHarness();
        var expected = await PartialPageAsync(harness, core);
        Assert.True(core.Length < IndexMinimum);

        foreach (var total in new[] { IndexMinimum, 9, 256 })
        {
            var missing = core.Concat(Enumerable.Range(0, total - core.Length).Select(i => "pad" + i)).ToArray();
            Assert.Equal(total, missing.Length);
            Assert.Equal(expected, await PartialPageAsync(harness, missing));

            var padSelectors = core.Concat(Enumerable.Range(0, total - core.Length).Select(i => i % 2 == 0 ? $"pad{i}.deep" : "zz" + i)).ToArray();
            Assert.Equal(expected, await PartialPageAsync(harness, padSelectors));

            var duplicates = core.Concat(Enumerable.Repeat(core[0], total - core.Length)).ToArray();
            Assert.Equal(expected, await PartialPageAsync(harness, duplicates));

            // The padding in front: the order of the selectors is not significant.
            Assert.Equal(expected, await PartialPageAsync(harness, [.. missing.Reverse()]));
        }
    }

    [Fact]
    public async Task Indexed_only_lists_write_the_expected_props()
    {
        var harness = SharedHarness();
        var pad = Enumerable.Range(0, 5).Select(i => "pad" + i);

        // Plain, dotted, missing and duplicate selectors; a shared key replaced by a page key; an Always prop and a dotted page key.
        string[] only = ["b", "c.d", "b", "missing", "over", "flag", "lazy", "a.x", "dot.top", "par1", .. pad];
        var page = await harness.PageAsync(PageProps(), c => c.AsPartial(string.Join(',', only)));
        Assert.Equal(
            """{"errors":{},"over":"page value","flag":"page flag","a":{"x":1},"b":3,"c":{"d":4},"lazy":7,"always":8,"par1":9,"dot":{"top":11}}""",
            page["props"]!.ToJsonString());
        Assert.Equal("""["errors","shared","over","flag"]""", page["sharedProps"]!.ToJsonString());
    }

    [Fact]
    public async Task Indexed_only_lists_keep_a_shared_key_that_is_not_replaced_and_skip_the_page_values_that_are_not_requested()
    {
        var harness = SharedHarness();
        string[] only = ["shared", "b", "pad0", "pad1", "pad2"];
        var page = await harness.PageAsync(PageProps(), c => c.AsPartial(string.Join(',', only)));
        Assert.Equal("""{"errors":{},"shared":1,"b":3,"always":8}""", page["props"]!.ToJsonString());
    }

    [Fact]
    public async Task A_256_selector_list_with_one_real_selector_keeps_that_prop_and_the_always_props()
    {
        var harness = SharedHarness();
        var only = new[] { "num" }.Concat(Enumerable.Range(0, 255).Select(i => "k" + i)).ToArray();
        Assert.Equal(256, only.Length);
        var page = await harness.PageAsync(PageProps(), c => c.AsPartial(string.Join(',', only)));
        var props = page["props"]!.AsObject();
        Assert.Equal(12, (int?)props["num"]);
        Assert.Equal(8, (int?)props["always"]);
        Assert.False(props.ContainsKey("b"));
        Assert.False(props.ContainsKey("plain"));
        Assert.False(props.ContainsKey("lazy"));
        Assert.False(props.ContainsKey("par1"));
    }

    [Fact]
    public async Task A_pooled_writer_does_not_filter_the_next_render_after_an_indexed_one()
    {
        var harness = SharedHarness();
        var fresh = await SharedHarness().PageAsync(PageProps(), c => c.AsInertia());
        var freshHtml = Harness.ParsePage(await Harness.ExecuteAsync(SharedHarness().Context(), Inertia.Render("TestComponent", PageProps())));
        string[] indexed = ["b", "c.d", "par1", "pad0", "pad1", "pad2", "pad3", "pad4", "pad5"];
        string[] unindexed = ["b", "par2"];
        var huge = new[] { "num" }.Concat(Enumerable.Range(0, 300).Select(i => "h" + i)).ToArray();

        for (var round = 0; round < 3; round++)
        {
            var partial = await harness.PageAsync(PageProps(), c => c.AsPartial(string.Join(',', indexed)));
            Assert.False(partial["props"]!.AsObject().ContainsKey("plain"));

            // A full render of the same component.
            Assert.Equal(fresh.ToJsonString(), (await harness.PageAsync(PageProps(), c => c.AsInertia())).ToJsonString());
            Assert.Equal(freshHtml.ToJsonString(), (await harness.PageAsync(PageProps())).ToJsonString());

            // A partial reload whose list is too short to be indexed, after an indexed one.
            var short1 = await harness.PageAsync(PageProps(), c => c.AsPartial(string.Join(',', unindexed)));
            Assert.Equal(await PartialPageAsync(SharedHarness(), unindexed), short1.ToJsonString());

            // A list over the 256-selector limit (an empty allowlist), then a full render again.
            var big = await harness.PageAsync(PageProps(), c => c.AsPartial(string.Join(',', huge)));
            // More than 256 selectors is ignored as an empty allowlist: only the Always props are written.
            Assert.Equal("""{"errors":{},"always":8}""", big["props"]!.ToJsonString());
            Assert.Equal(fresh.ToJsonString(), (await harness.PageAsync(PageProps(), c => c.AsInertia())).ToJsonString());

            // A partial reload of another component is not filtered either.
            var other = await harness.PageAsync(PageProps(), c => c.AsPartial(string.Join(',', indexed), component: "Other"));
            Assert.Equal(fresh["props"]!.ToJsonString(), other["props"]!.ToJsonString());
        }
    }

    [Fact]
    public async Task An_indexed_except_list_and_an_except_only_combination_match_the_unindexed_result()
    {
        var harness = SharedHarness();
        var pad = string.Join(',', Enumerable.Range(0, 6).Select(i => "pad" + i));
        var plainExpected = (await harness.PageAsync(PageProps(), c => c.AsPartial("b,c.d", except: "c.d"))).ToJsonString();
        var padded = (await harness.PageAsync(PageProps(), c => c.AsPartial("b,c.d," + pad, except: "c.d"))).ToJsonString();
        Assert.Equal(plainExpected, padded);
    }

    // The same rendering with the default option shares, so the cached sharedProps list is checked against its own repeat.
    private static async Task<string> BodyAsync(Harness harness, Func<IResult> make, bool json, Action<HttpContext>? arrange = null)
    {
        var context = harness.Context();
        if (json) context.AsInertia();
        arrange?.Invoke(context);
        return await Harness.ExecuteAsync(context, make());
    }

    private static async Task AssertSharedKeysAsync(Harness harness, Func<IResult> make, string? expectedKeys, Action<HttpContext>? arrange = null)
    {
        // Warm the caches with the default request first, and check afterwards that the variant did not change it.
        var warm = new[] { await BodyAsync(harness, make, json: false), await BodyAsync(harness, make, json: true) };
        foreach (var json in new[] { false, true })
        {
            var first = await BodyAsync(harness, make, json, arrange);
            var second = await BodyAsync(harness, make, json, arrange);
            Assert.Equal(first, second);
            var keys = Harness.ParsePage(first)["sharedProps"];
            if (expectedKeys is null) Assert.Null(keys);
            else Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expectedKeys), keys), $"Expected {expectedKeys}, got {keys?.ToJsonString()}");
        }

        Assert.Equal(warm[0], await BodyAsync(harness, make, json: false));
        Assert.Equal(warm[1], await BodyAsync(harness, make, json: true));
    }

    private static Harness TwoShares(Action<InertiaOptions>? more = null) =>
        new(o =>
        {
            o.Share("a", 1).Share("b", _ => "B");
            more?.Invoke(o);
        });

    private static Func<IResult> Page(object? props = null) => () => Inertia.Render("TestComponent", props);

    [Fact]
    public async Task The_cached_shared_key_list_matches_the_default_shares()
    {
        await AssertSharedKeysAsync(TwoShares(), Page(new InertiaProps { ["title"] = "Home" }), """["errors","a","b"]""");
        await AssertSharedKeysAsync(new Harness(), Page(), """["errors"]""");
    }

    [Fact]
    public async Task A_request_share_lists_its_key_without_leaking_into_the_cached_list()
    {
        await AssertSharedKeysAsync(TwoShares(), Page(), """["errors","a","b","r"]""", c => c.Inertia().Share("r", 1));
        // A request share named like an option share replaces its value and keeps its place.
        await AssertSharedKeysAsync(TwoShares(), Page(), """["errors","a","b"]""", c => c.Inertia().Share("a", "request"));
        var page = Harness.ParsePage(await BodyAsync(TwoShares(), Page(), json: true, c => c.Inertia().Share("a", "request")));
        Assert.Equal("""{"errors":{},"a":"request","b":"B"}""", page["props"]!.ToJsonString());
    }

    [Fact]
    public async Task A_head_prop_is_listed_as_shared_without_leaking_into_the_cached_list()
    {
        var harness = TwoShares();
        await AssertSharedKeysAsync(harness, () => Inertia.Render("TestComponent").WithHead(h => h.Title("Home")), """["errors","a","b","head"]""");
        var plain = await BodyAsync(harness, Page(), json: true);
        Assert.Equal("""["errors","a","b"]""", Harness.ParsePage(plain)["sharedProps"]!.ToJsonString());
    }

    [Fact]
    public async Task Cleared_and_omitted_shared_data_list_only_errors()
    {
        await AssertSharedKeysAsync(TwoShares(), Page(), """["errors"]""", c => c.Inertia().FlushShared());
        await AssertSharedKeysAsync(TwoShares(), Page(), """["errors"]""", c => c.Inertia().OmitSharedData = true);
        await AssertSharedKeysAsync(TwoShares(), Page(), """["errors","r"]""", c => c.Inertia().FlushShared().Share("r", 1));
    }

    [Fact]
    public async Task Hidden_shared_keys_stay_hidden_before_and_after_the_cache_is_filled()
    {
        var harness = TwoShares(o => o.ExposeSharedPropKeys = false);
        await AssertSharedKeysAsync(harness, Page(new InertiaProps { ["t"] = 1 }), null);
        var page = Harness.ParsePage(await BodyAsync(harness, Page(), json: true));
        Assert.Equal("""{"errors":{},"a":1,"b":"B"}""", page["props"]!.ToJsonString());
    }

    [Fact]
    public async Task A_dotted_option_key_lists_its_top_level_key_once()
    {
        var harness = new Harness(o => o.Share("auth.user", 1).Share("x", 3).Share("auth.team", 2));
        await AssertSharedKeysAsync(harness, Page(), """["errors","auth","x"]""");
        var page = Harness.ParsePage(await BodyAsync(harness, Page(), json: true));
        Assert.Equal("""{"errors":{},"x":3,"auth":{"user":1,"team":2}}""", page["props"]!.ToJsonString());
    }

    [Fact]
    public async Task An_option_share_named_errors_keeps_the_errors_key_first_and_listed_once()
    {
        var harness = new Harness(o => o.Share("a", 1).Share("errors", "shared errors").Share("b", 2));
        await AssertSharedKeysAsync(harness, Page(), """["errors","a","b"]""");
        var page = Harness.ParsePage(await BodyAsync(harness, Page(), json: true));
        Assert.Equal("""{"errors":"shared errors","a":1,"b":2}""", page["props"]!.ToJsonString());

        // Request errors do not replace a configured share that is not the empty errors prop.
        var withErrors = Harness.ParsePage(await BodyAsync(harness, Page(), json: true, c => c.Inertia().WithErrors(new Dictionary<string, string> { ["n"] = "bad" })));
        Assert.Equal("""{"errors":"shared errors","a":1,"b":2}""", withErrors["props"]!.ToJsonString());
    }

    [Fact]
    public async Task A_page_prop_that_replaces_a_share_keeps_the_cached_list()
    {
        var harness = TwoShares();
        await AssertSharedKeysAsync(harness, Page(new InertiaProps { ["a"] = 99, ["errors"] = "page" }), """["errors","a","b"]""");
        var page = Harness.ParsePage(await BodyAsync(harness, Page(new InertiaProps { ["a"] = 99 }), json: true));
        Assert.Equal("""{"errors":{},"a":99,"b":"B"}""", page["props"]!.ToJsonString());
    }

    [Fact]
    public async Task Shared_keys_with_markup_and_non_ascii_characters_are_encoded_like_any_other_key()
    {
        var harness = new Harness(o => o.Share("a<b", 1).Share("café", 2).Share("q\"uote", 3).Share("\u2028", 4).Share("</script>", 5));
        await AssertSharedKeysAsync(harness, Page(), """["errors","a<b","café","q\"uote","\u2028","</script>"]""");

        var html = await BodyAsync(harness, Page(), json: false);
        var json = await BodyAsync(harness, Page(), json: true);
        Assert.Contains("\"sharedProps\":[\"errors\",\"a\\u003Cb\",\"café\",\"q\\u0022uote\",\"\\u2028\",\"\\u003C\\u002Fscript\\u003E\"]", html, StringComparison.Ordinal);
        Assert.Contains("\"sharedProps\":[\"errors\",\"a<b\",\"café\",\"q\\\"uote\",\"\\u2028\",\"</script>\"]", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_indented_writer_writes_the_cached_list_one_key_per_line()
    {
        var harness = new Harness(o => o.Share("a", 1).Share("b", 2), configureServices: services =>
            services.ConfigureHttpJsonOptions(o => o.SerializerOptions.WriteIndented = true));
        var json = await BodyAsync(harness, Page(), json: true);
        Assert.Equal(json, await BodyAsync(harness, Page(), json: true));
        var normalized = json.Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains("\"sharedProps\": [\n    \"errors\",\n    \"a\",\n    \"b\"\n  ]", normalized, StringComparison.Ordinal);
        Assert.Contains("\"errors\": {}", normalized, StringComparison.Ordinal);
        await AssertSharedKeysAsync(harness, Page(), """["errors","a","b"]""");
    }

    [Fact]
    public async Task A_share_added_after_the_first_render_is_listed_by_the_next_render()
    {
        var harness = new Harness(o => o.Share("a", 1));
        var options = harness.Services.GetRequiredService<IOptions<InertiaOptions>>().Value;
        Assert.Equal("""["errors","a"]""", Harness.ParsePage(await BodyAsync(harness, Page(), json: false))["sharedProps"]!.ToJsonString());
        Assert.Equal("""["errors","a"]""", Harness.ParsePage(await BodyAsync(harness, Page(), json: true))["sharedProps"]!.ToJsonString());

        options.Share("late", 2);
        foreach (var json in new[] { false, true })
        {
            var page = Harness.ParsePage(await BodyAsync(harness, Page(), json));
            Assert.Equal("""["errors","a","late"]""", page["sharedProps"]!.ToJsonString());
            Assert.Equal("""{"errors":{},"a":1,"late":2}""", page["props"]!.ToJsonString());
        }

        options.Share("later", _ => 3).Share("a", 5);
        foreach (var json in new[] { false, true })
        {
            var page = Harness.ParsePage(await BodyAsync(harness, Page(), json));
            Assert.Equal("""["errors","a","late","later"]""", page["sharedProps"]!.ToJsonString());
            Assert.Equal("""{"errors":{},"a":5,"late":2,"later":3}""", page["props"]!.ToJsonString());
        }
    }

    [Fact]
    public async Task Empty_errors_are_written_on_full_visits_partial_reloads_and_except_reloads()
    {
        var harness = new Harness();
        var props = new InertiaProps { ["a"] = 1, ["b"] = 2 };

        var html = await harness.PageAsync(props);
        Assert.Equal("""{"component":"TestComponent","props":{"errors":{},"a":1,"b":2},"url":"/","version":"","sharedProps":["errors"]}""", html.ToJsonString());
        var full = await harness.PageAsync(props, c => c.AsInertia());
        Assert.Equal(html.ToJsonString(), full.ToJsonString());
        var raw = await BodyAsync(harness, Page(props), json: true);
        Assert.StartsWith("""{"component":"TestComponent","props":{"errors":{},"a":1,"b":2}""", raw, StringComparison.Ordinal);

        Assert.Equal("""{"errors":{},"a":1}""", (await harness.PageAsync(props, c => c.AsPartial("a")))["props"]!.ToJsonString());
        Assert.Equal("""{"errors":{}}""", (await harness.PageAsync(props, c => c.AsPartial("zzz")))["props"]!.ToJsonString());
        Assert.Equal("""{"errors":{},"b":2}""", (await harness.PageAsync(props, c => c.AsPartial(except: "a,errors")))["props"]!.ToJsonString());
        Assert.Equal("""{"errors":{},"b":2}""", (await harness.PageAsync(props, c => c.AsPartial("a,b", except: "a")))["props"]!.ToJsonString());
        Assert.Equal("""{"errors":{}}""", (await harness.PageAsync(null))["props"]!.ToJsonString());
    }

    [Fact]
    public async Task Empty_errors_with_a_devtools_capture_are_recorded_and_the_bytes_do_not_change()
    {
        var harness = new Harness(environment: "Development", configureServices: services => services.AddInertiaDevTools());
        _ = harness.Services.GetRequiredService<DevToolsRecorder>();
        var props = new InertiaProps { ["a"] = 1 };
        var plain = await BodyAsync(harness, Page(props), json: true);

        var recorded = harness.Context().AsInertia();
        var capture = new DevToolsCapture(Guid.NewGuid().ToString("N"), Stopwatch.GetTimestamp(), 1024);
        recorded.Features.Set(capture);
        var withCapture = await Harness.ExecuteAsync(recorded, Inertia.Render("TestComponent", props));

        Assert.Equal(plain, withCapture);
        Assert.Contains("errors", capture.PropMetadata.Keys);
        Assert.Contains("a", capture.PropMetadata.Keys);
        Assert.Equal("always", (string?)capture.PropMetadata["errors"]["inertiaType"]);
        Assert.Equal(withCapture, System.Text.Encoding.UTF8.GetString(capture.PageJson!));

        // The pooled writer drops the capture: the next render records nothing into it.
        var count = capture.PropMetadata.Count;
        Assert.Equal(plain, await BodyAsync(harness, Page(props), json: true));
        Assert.Equal(count, capture.PropMetadata.Count);

        // A capture on a partial reload sees errors as well.
        var partial = harness.Context().AsPartial("a");
        var partialCapture = new DevToolsCapture(Guid.NewGuid().ToString("N"), Stopwatch.GetTimestamp(), 1024);
        partial.Features.Set(partialCapture);
        var partialBody = await Harness.ExecuteAsync(partial, Inertia.Render("TestComponent", props));
        Assert.Contains("\"props\":{\"errors\":{},\"a\":1}", partialBody, StringComparison.Ordinal);
        Assert.Contains("errors", partialCapture.PropMetadata.Keys);
    }

    [Fact]
    public async Task Real_errors_replace_the_empty_ones_without_changing_the_next_render()
    {
        var harness = new Harness();
        var errors = new Dictionary<string, string> { ["name"] = "Required" };
        var props = new InertiaProps { ["a"] = 1 };

        Assert.Equal("""{"errors":{"name":"Required"},"a":1}""", (await harness.PageAsync(props, c => c.Inertia().WithErrors(errors)))["props"]!.ToJsonString());
        Assert.Equal("""{"errors":{},"a":1}""", (await harness.PageAsync(props))["props"]!.ToJsonString());
        Assert.Equal("""{"errors":{"name":"Required"},"a":1}""", (await harness.PageAsync(props, c => c.AsPartial("a").Inertia().WithErrors(errors)))["props"]!.ToJsonString());
        Assert.Equal("""{"errors":{"name":"Required"}}""", (await harness.PageAsync(props, c => c.AsPartial("zzz").Inertia().WithErrors(errors)))["props"]!.ToJsonString());
        Assert.Equal("""{"errors":{},"a":1}""", (await harness.PageAsync(props))["props"]!.ToJsonString());
    }

    [Fact]
    public async Task An_errors_page_prop_or_a_dotted_errors_key_never_alters_the_empty_errors_of_the_next_render()
    {
        var harness = new Harness();
        var clean = new InertiaProps { ["a"] = 1 };
        Assert.Equal("""{"errors":{},"a":1}""", (await harness.PageAsync(clean))["props"]!.ToJsonString());

        // What a dotted errors key renders is whatever the unpacking gives; it must not leak into the shared empty errors object.
        var dotted = (await harness.PageAsync(new InertiaProps { ["a"] = 1, ["errors.field"] = "x" }))["props"]!.ToJsonString();
        Assert.Equal(dotted, (await new Harness().PageAsync(new InertiaProps { ["a"] = 1, ["errors.field"] = "x" }))["props"]!.ToJsonString());
        Assert.Equal("""{"errors":{},"a":1}""", (await harness.PageAsync(clean))["props"]!.ToJsonString());
        await harness.PageAsync(new InertiaProps { ["a"] = 1, ["errors.field"] = "x" }, c => c.AsPartial("a"));
        await harness.PageAsync(new InertiaProps { ["a"] = 1, ["errors.field"] = "x", ["errors.other.deep"] = 1 });
        Assert.Equal("""{"errors":{},"a":1}""", (await harness.PageAsync(clean))["props"]!.ToJsonString());
        Assert.Equal("""{"errors":{},"a":1}""", (await harness.PageAsync(clean, c => c.AsPartial("a")))["props"]!.ToJsonString());

        Assert.Equal("""{"errors":"page","a":1}""", (await harness.PageAsync(new InertiaProps { ["a"] = 1, ["errors"] = "page" }))["props"]!.ToJsonString());
        Assert.Equal("""{"errors":{},"a":1}""", (await harness.PageAsync(clean))["props"]!.ToJsonString());
    }

    [Theory]
    [InlineData(16)]
    [InlineData(17)]
    public async Task Dotted_entries_are_released_after_a_failed_or_cancelled_render(int count)
    {
        var harness = new Harness();
        var props = new InertiaProps(count);
        for (var i = 0; i < count - 1; i++) props[$"user{i}.name"] = "private";
        props["last.value"] = Inertia.Prop(new Func<int>(() => throw new InvalidOperationException("loader")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => harness.PageAsync(props));
        props["last.value"] = Inertia.Prop(new Func<int>(() => throw new OperationCanceledException()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.PageAsync(props));
        var clean = await harness.PageAsync(new InertiaProps { ["last.value"] = 42 });
        Assert.Equal("""{"errors":{},"last":{"value":42}}""", clean["props"]!.ToJsonString());
    }

    [Fact]
    public async Task Repeated_dotted_prefixes_keep_empty_segments_and_ordinal_names()
    {
        var props = new InertiaProps { ["user..name"] = "A", ["user..Name"] = "B", ["user.tail."] = 1 };
        for (var i = 0; i < 40; i++) props[$"account.settings.field{i}"] = i;
        var page = (await new Harness().PageAsync(props))["props"]!;
        Assert.Equal("""{"":{"name":"A","Name":"B"},"tail":{"":1}}""", page["user"]!.ToJsonString());
        Assert.Equal(39, (int?)page["account"]!["settings"]!["field39"]);
    }

    // Deviation 19: dot keys under errors are set on a copy of the errors, which stays Always.
    [Fact]
    public async Task Dot_keys_under_errors_keep_validation_errors_and_stay_in_partial_reloads()
    {
        var harness = new Harness();
        InertiaProps Dotted() => new() { ["a"] = 1, ["errors.field"] = "x", ["errors.nested.deep"] = 2 };
        var errors = new Dictionary<string, string> { ["name"] = "Required" };

        Assert.Equal("""{"errors":{"field":"x","nested":{"deep":2}},"a":1}""", (await harness.PageAsync(Dotted()))["props"]!.ToJsonString());
        Assert.Equal("""{"errors":{"name":"Required","field":"x","nested":{"deep":2}},"a":1}""",
            (await harness.PageAsync(Dotted(), c => c.Inertia().WithErrors(errors)))["props"]!.ToJsonString());
        Assert.Equal("""{"errors":{"field":"x","nested":{"deep":2}},"a":1}""", (await harness.PageAsync(Dotted(), c => c.AsPartial("a")))["props"]!.ToJsonString());
        Assert.Equal("""{"errors":{"name":"Required","field":"x","nested":{"deep":2}},"a":1}""",
            (await harness.PageAsync(Dotted(), c => c.AsPartial("a").Inertia().WithErrors(errors)))["props"]!.ToJsonString());
        Assert.Equal("""{"errors":{"field":"x","nested":{"deep":2}}}""", (await harness.PageAsync(Dotted(), c => c.AsPartial("zzz")))["props"]!.ToJsonString());

        // A dot key overrides a validation error of the same name; the shared empty errors object is never changed.
        Assert.Equal("""{"errors":{"name":"page"}}""",
            (await harness.PageAsync(new InertiaProps { ["errors.name"] = "page" }, c => c.Inertia().WithErrors(errors)))["props"]!.ToJsonString());
        Assert.Equal("""{"errors":{},"a":1}""", (await harness.PageAsync(new InertiaProps { ["a"] = 1 }))["props"]!.ToJsonString());

        // An errors page prop that is not the Always errors prop is unpacked as before.
        Assert.Equal("""{"errors":{"field":"x"}}""",
            (await harness.PageAsync(new InertiaProps { ["errors"] = "page", ["errors.field"] = "x" }))["props"]!.ToJsonString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_cancelled_request_writes_nothing_with_or_without_option_shares(bool withShares)
    {
        var harness = new Harness(o => { if (withShares) o.Share("a", 1).Share("b", _ => 2); });
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var context = harness.Context().AsInertia();
        context.RequestAborted = cancelled.Token;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Inertia.Render("TestComponent", new InertiaProps { ["a"] = 1 }).ExecuteAsync(context));
        Assert.Equal(0, ((MemoryStream)context.Response.Body).Length);

        // The pooled writer and the caches are fine afterwards.
        var page = await harness.PageAsync(new InertiaProps { ["z"] = 1 }, c => c.AsInertia());
        Assert.Equal(withShares ? """{"errors":{},"a":1,"b":2,"z":1}""" : """{"errors":{},"z":1}""", page["props"]!.ToJsonString());
    }

    [Fact]
    public async Task A_request_cancelled_by_a_share_factory_stops_before_the_next_share()
    {
        using var cancel = new CancellationTokenSource();
        var second = 0;
        var harness = new Harness(o => o
            .Share("a", _ => { cancel.Cancel(); return 1; })
            .Share("b", _ => { second++; return 2; }));
        var context = harness.Context().AsInertia();
        context.RequestAborted = cancel.Token;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Inertia.Render("TestComponent").ExecuteAsync(context));
        Assert.Equal(0, second);
        Assert.Equal(0, ((MemoryStream)context.Response.Body).Length);
    }

    [Fact]
    public async Task Leaf_values_of_every_common_type_are_written_the_same_as_before()
    {
        var harness = new Harness();
        var now = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var guid = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var props = new InertiaProps
        {
            ["s"] = "a\"<é",
            ["i"] = int.MinValue,
            ["t"] = true,
            ["f"] = false,
            ["l"] = long.MaxValue,
            ["d"] = 1.5,
            ["m"] = 2.25m,
            ["o"] = now,
            ["g"] = guid,
            ["n"] = null,
            ["lazy"] = Inertia.Prop(() => "x"),
            ["list"] = new object?[] { 1, "two", false, 3L },
        };
        var page = await harness.PageAsync(props, c => c.AsInertia());
        Assert.Equal(
            """{"errors":{},"s":"a\u0022\u003C\u00E9","i":-2147483648,"t":true,"f":false,"l":9223372036854775807,"d":1.5,"m":2.25,"o":"2026-01-02T03:04:05\u002B00:00","g":"11111111-2222-3333-4444-555555555555","n":null,"lazy":"x","list":[1,"two",false,3]}""",
            JsonNode.Parse(await BodyAsync(harness, Page(props), json: true))!["props"]!.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Default }));
        Assert.Equal("a\"<é", (string?)page["props"]!["s"]);
    }
}
