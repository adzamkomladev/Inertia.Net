using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.Tests;

/// <summary>The page envelope: key order, omission rules, shared props, errors, flash, $bigint and HTML-safe escaping.</summary>
public class PageWriterTests
{
    // Recorded before unrequested plain props were skipped on "only" reloads. "flag": a plain page value replaces a shared Always;
    // "notice.text": a dotted plain value replaces part of an Always parent.
    private static readonly Dictionary<string, string> ExpectedOnlyPages = new()
    {
        ["a.x"] = """{"component":"TestComponent","props":{"errors":{},"a":{"x":1},"always":8},"url":"/","version":"","sharedProps":["errors","shared","over","flag"]}""",
        ["c"] = """{"component":"TestComponent","props":{"errors":{},"c":{"d":4,"e":5,"f":6},"always":8},"url":"/","version":"","sharedProps":["errors","shared","over","flag"]}""",
        ["missing"] = """{"component":"TestComponent","props":{"errors":{},"always":8},"url":"/","version":"","sharedProps":["errors","shared","over","flag"]}""",
        ["except:b,a"] = """{"component":"TestComponent","props":{"errors":{},"shared":1,"over":"page value","flag":"page flag","plain":{"x":1},"c":{"d":4,"e":5,"f":6},"lazy":7,"always":8,"notice":{"text":"replacement"}},"url":"/","version":"","sharedProps":["errors","shared","over","flag"]}""",
        ["b,c.d,a.x,plain,over,flag,lazy,always,missing"] = """{"component":"TestComponent","props":{"errors":{},"over":"page value","flag":"page flag","a":{"x":1},"plain":{"x":1},"b":3,"c":{"d":4},"lazy":7,"always":8},"url":"/","version":"","sharedProps":["errors","shared","over","flag"]}""",
        ["b"] = """{"component":"TestComponent","props":{"errors":{},"b":3,"always":8},"url":"/","version":"","sharedProps":["errors","shared","over","flag"]}""",
        ["b,c.d"] = """{"component":"TestComponent","props":{"errors":{},"b":3,"c":{"d":4},"always":8},"url":"/","version":"","sharedProps":["errors","shared","over","flag"]}""",
    };

    [Theory]
    [InlineData("b")]
    [InlineData("b,c.d")]
    [InlineData("a.x")]
    [InlineData("c")]
    [InlineData("missing")]
    [InlineData("b,c.d,a.x,plain,over,flag,lazy,always,missing")]
    [InlineData("except:b,a")]
    public async Task Only_reloads_write_the_same_props_whatever_is_skipped(string only)
    {
        var harness = new Harness(o => o.Share("shared", 1).Share("over", "shared value").Share("flag", Inertia.Always("shared always")));
        var page = await harness.PageAsync(new InertiaProps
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
        }, c => { if (only.StartsWith("except:", StringComparison.Ordinal)) c.AsPartial(except: only[7..]); else c.AsPartial(only); });
        Assert.Equal(ExpectedOnlyPages[only], page.ToJsonString());
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(1024)]
    [InlineData(2048)]
    public async Task Narrow_reload_of_a_large_page_keeps_overrides_and_extra_entries(int keyCount)
    {
        var harness = new Harness(o => o.Share("over", "shared").Share("flag", Inertia.Always(true)));
        var props = new InertiaProps { ["over"] = "page", ["flag"] = false };
        for (var i = 0; i < keyCount - 5; i++) props["p" + i] = i;
        props["always"] = Inertia.Always(42);
        props["details.hidden"] = 1;
        props["details.name"] = "last";

        var page = await harness.PageAsync(props, c => c.AsPartial("details.name,over"));
        Assert.Equal("""{"errors":{},"over":"page","always":42,"details":{"name":"last"}}""", page["props"]!.ToJsonString());
        Assert.Equal("""["errors","over","flag"]""", page["sharedProps"]!.ToJsonString());
    }

    [Fact]
    public async Task Wide_reload_of_a_large_page_keeps_selected_keys_in_page_order()
    {
        var props = new InertiaProps();
        for (var i = 0; i < 2048; i++) props["p" + i] = i;
        var selected = Enumerable.Range(0, InertiaRequest.MaxListEntries).Select(i => "p" + (8 * i + 7)).ToArray();
        var only = string.Join(',', selected.Reverse());

        var page = await new Harness().PageAsync(props, c => c.AsPartial(only));
        Assert.Equal(selected.Prepend("errors"), page["props"]!.AsObject().Select(p => p.Key));
    }

    // Recorded before unrequested lazy props were skipped on "only" reloads: their metadata must not change.
    private static readonly Dictionary<string, string> ExpectedOnlyLazyPages = new()
    {
        ["b"] = """{"component":"TestComponent","props":{"errors":{},"b":3,"always":10},"url":"/","version":"","sharedProps":["errors","shared"]}""",
        ["deferred"] = """{"component":"TestComponent","props":{"errors":{},"deferred":4,"always":10},"url":"/","version":"","sharedProps":["errors","shared"]}""",
        ["once,merged"] = """{"component":"TestComponent","props":{"errors":{},"once":5,"merged":[6],"always":10},"url":"/","version":"","sharedProps":["errors","shared"],"mergeProps":["merged"],"onceProps":{"once":{"prop":"once","expiresAt":null}}}""",
        ["live,scroll"] = """{"component":"TestComponent","props":{"errors":{},"scroll":{"data":[8]},"live":9,"always":10},"url":"/","version":"","sharedProps":["errors","shared"],"mergeProps":["scroll.data"],"scrollProps":{"scroll":{"pageName":"page","previousPage":null,"nextPage":2,"currentPage":1,"reset":false}},"liveProps":{"live":{"listeners":[{"channel":{"name":"orders.1","type":"private"},"events":["OrderUpdated"]}]}}}""",
        ["missing"] = """{"component":"TestComponent","props":{"errors":{},"always":10},"url":"/","version":"","sharedProps":["errors","shared"]}""",
    };

    [Theory]
    [InlineData("b")]
    [InlineData("deferred")]
    [InlineData("once,merged")]
    [InlineData("live,scroll")]
    [InlineData("missing")]
    public async Task Only_reloads_keep_the_metadata_of_unrequested_lazy_props(string only)
    {
        var updated = new LiveEvent("OrderUpdated", LiveChannel.Private("orders.1"));
        var harness = new Harness(o => o.Share("shared", Inertia.Prop(() => 0)));
        var page = await harness.PageAsync(new InertiaProps
        {
            ["b"] = 3,
            ["lazy"] = Inertia.Prop(() => 1),
            ["optional"] = Inertia.Optional(() => 2),
            ["deferred"] = Inertia.Defer(() => 4, "group"),
            ["once"] = Inertia.Once(() => 5),
            ["merged"] = Inertia.Merge(() => new[] { 6 }),
            ["deep"] = Inertia.DeepMerge(() => new Dictionary<string, int> { ["k"] = 7 }),
            ["scroll"] = Inertia.Scroll(() => new { data = new[] { 8 } }, metadata: new ScrollMetadata(NextPage: 2, CurrentPage: 1)),
            ["live"] = Inertia.Prop(() => 9).Live(updated),
            ["always"] = Inertia.Always(10),
        }, c => c.AsPartial(only));
        Assert.Equal(ExpectedOnlyLazyPages[only], page.ToJsonString());
    }

    [Fact]
    public async Task A_page_key_overrides_a_shared_key_and_a_mask_collision_is_not_an_override()
    {
        // "abc" and "aac" share a bit in the shared-key mask; only "abc" is a shared key.
        var harness = new Harness(o => o.Share("abc", 1).Share("xyz", 2).Share("abc", 3));
        var page = await harness.PageAsync(new InertiaProps { ["aac"] = 20, ["abc"] = 10, ["errors"] = "page" });
        Assert.Equal("""{"errors":"page","abc":10,"xyz":2,"aac":20}""", page["props"]!.ToJsonString());
        Assert.Equal("""["errors","abc","xyz"]""", page["sharedProps"]!.ToJsonString());
    }

    [Fact]
    public async Task Minimal_page_has_only_the_required_keys()
    {
        var page = await new Harness().PageAsync(null);
        JsonAssert.Equal("""{"component":"TestComponent","props":{"errors":{}},"url":"/","version":"","sharedProps":["errors"]}""", page);

        var bare = await new Harness(o => o.ExposeSharedPropKeys = false).PageAsync(null);
        Assert.Equal(["component", "props", "url", "version"], bare.Select(p => p.Key));
    }

    [Fact]
    public async Task Keys_follow_the_protocol_order()
    {
        var harness = new Harness(o =>
        {
            o.EncryptHistory = true;
            o.PreserveBigIntegers = true;
        });

        var page = await harness.PageAsync(
            new InertiaProps
            {
                ["merge"] = Inertia.Merge(new[] { 1 }).Append(matchOn: "id"),
                ["prepend"] = Inertia.Merge(new[] { 1 }).Prepend(),
                ["deep"] = Inertia.DeepMerge(new InertiaProps { ["a"] = 1 }),
                ["deferred"] = Inertia.Defer(() => 1),
                ["rescued"] = Inertia.Prop<int>(() => throw new InvalidOperationException()).Rescue(),
                ["scroll"] = Inertia.Scroll(new PagedUsers([], 1, false)),
                ["once"] = Inertia.Once(() => 1),
                ["live"] = Inertia.Prop(() => 1).Live(new LiveEvent("Changed", LiveChannel.Public("live"))),
            },
            c => c.Inertia().ClearHistory().PreserveFragment().Flash("toast", "Saved"));

        Assert.Equal(
            [
                "component", "props", "url", "version", "sharedProps", "mergeProps", "prependProps", "deepMergeProps", "matchPropsOn",
                "deferredProps", "rescuedProps", "scrollProps", "onceProps", "liveProps", "preserveBigIntegers", "clearHistory", "encryptHistory", "flash", "preserveFragment",
            ],
            page.Select(p => p.Key));
        Assert.True((bool)page["clearHistory"]!);
        Assert.True((bool)page["encryptHistory"]!);
        Assert.True((bool)page["preserveFragment"]!);
        Assert.True((bool)page["preserveBigIntegers"]!);
    }

    [Fact]
    public async Task Per_request_encrypt_history_overrides_the_option()
    {
        var on = await new Harness().PageAsync(null, c => c.Inertia().EncryptHistory());
        Assert.True((bool)on["encryptHistory"]!);

        var off = await new Harness(o => o.EncryptHistory = true).PageAsync(null, c => c.Inertia().EncryptHistory(false));
        JsonAssert.Missing(off, "encryptHistory");
    }

    [Fact]
    public async Task Version_comes_from_the_resolver_then_the_option()
    {
        Assert.Equal("", (string?)(await new Harness().PageAsync(null))["version"]);
        Assert.Equal("v1", (string?)(await new Harness(o => o.Version = "v1").PageAsync(null))["version"]);
        var resolved = await new Harness(o =>
        {
            o.Version = "v1";
            o.VersionResolver = ctx => "v-" + ctx.Request.Path.Value!.Trim('/');
        }).PageAsync(null, url: "/x");
        Assert.Equal("v-x", (string?)resolved["version"]);
    }

    [Fact]
    public async Task Flash_is_emitted_only_when_present()
    {
        JsonAssert.Missing(await new Harness().PageAsync(null), "flash");

        using var raw = JsonDocument.Parse("""{"a":[1,"</script>"]}""");
        var page = await new Harness().PageAsync(null, c => c.Inertia().Flash("toast", "Saved").Flash("raw", raw.RootElement.Clone()).Flash("none", null));
        JsonAssert.Equal("""{"toast":"Saved","raw":{"a":[1,"</script>"]},"none":null}""", page["flash"]);
    }

    [Fact]
    public async Task Shared_props_are_merged_under_page_props_and_listed()
    {
        var harness = new Harness(o => o
            .Share("appName", "Demo")
            .Share("auth.user", ctx => "user-for-" + ctx.Request.Path)
            .Share("static", new InertiaProps { ["x"] = 1 }));

        var page = await harness.PageAsync(
            new InertiaProps { ["appName"] = "Page wins", ["title"] = "Home" },
            c => c.Inertia().Share("requestShared", 42).Share("static", "request wins"),
            url: "/home");

        JsonAssert.Equal(
            """{"errors":{},"appName":"Page wins","auth":{"user":"user-for-/home"},"static":"request wins","requestShared":42,"title":"Home"}""",
            page["props"]);
        JsonAssert.Equal("""["errors","appName","auth","static","requestShared"]""", page["sharedProps"]);

        var hidden = await new Harness(o =>
        {
            o.ExposeSharedPropKeys = false;
            o.Share("appName", "Demo");
        }).PageAsync(null);
        Assert.Equal("Demo", (string?)hidden["props"]!["appName"]);
        JsonAssert.Missing(hidden, "sharedProps");
    }

    [Fact]
    public async Task Dotted_shared_keys_are_listed_once_by_their_top_level_key()
    {
        var harness = new Harness(o => o.Share("auth.user", 1).Share("appName", "Demo").Share("auth.team", 2));

        var page = await harness.PageAsync(new InertiaProps { ["title"] = "Home" }, c => c.Inertia().Share("auth", 3).Share("flags.beta", true));

        JsonAssert.Equal("""["errors","auth","appName","flags"]""", page["sharedProps"]);
    }

    [Fact]
    public async Task Pooled_writers_carry_nothing_into_the_next_render()
    {
        var harness = new Harness();
        InertiaProps Busy() => new()
        {
            ["deferred"] = Inertia.Defer(() => 1, "group"),
            ["merged"] = Inertia.Merge(new[] { 1, 2 }),
            ["once"] = Inertia.Once(() => "x"),
            ["nested"] = new InertiaProps { ["deep"] = new InertiaProps { ["deeper"] = new string('p', 2000) } },
        };

        await harness.PageAsync(Busy(), c => c.AsInertia());
        await harness.PageAsync(Busy(), c => c.AsPartial(only: "merged", except: "nested"));
        await harness.PageAsync(Busy());
        await Assert.ThrowsAsync<InvalidOperationException>(() => harness.PageAsync(new InertiaProps
        {
            ["first"] = Inertia.Merge(new[] { 1 }),
            ["nested"] = new InertiaProps { ["broken"] = Inertia.Prop<int>(() => throw new InvalidOperationException("boom")) },
        }, c => c.AsInertia()));

        var plain = new InertiaProps { ["title"] = "Home" };
        var fresh = new Harness();
        foreach (var arrange in new Action<HttpContext>?[] { c => c.AsInertia(), null })
        {
            var expected = await fresh.PageAsync(plain, arrange);
            Assert.Equal(expected.ToJsonString(), (await harness.PageAsync(plain, arrange)).ToJsonString());
        }
    }

    [Fact]
    public async Task Shared_props_are_filtered_like_page_props()
    {
        var page = await new Harness(o => o.Share("appName", "Demo").Share("always", Inertia.Always("yes")))
            .PageAsync(new InertiaProps { ["a"] = 1 }, c => c.AsPartial("a"));
        JsonAssert.Equal("""{"errors":{},"always":"yes","a":1}""", page["props"]);
    }

    [Fact]
    public async Task Errors_are_always_present_and_survive_partial_reloads()
    {
        var page = await new Harness().PageAsync(
            new InertiaProps { ["a"] = 1, ["b"] = 2 },
            c => c.AsPartial("a", "errors").Inertia().WithErrors(new Dictionary<string, string> { ["name"] = "Required" }));
        JsonAssert.Equal("""{"errors":{"name":"Required"},"a":1}""", page["props"]);
    }

    [Fact]
    public async Task Errors_use_the_first_message_unless_with_all_errors()
    {
        var errors = new Dictionary<string, string[]> { ["name"] = ["Required", "Too short"], ["email"] = ["Invalid"] };

        var first = await new Harness().PageAsync(null, c => c.Inertia().WithErrors(errors));
        JsonAssert.Equal("""{"name":"Required","email":"Invalid"}""", first["props"]!["errors"]);

        var all = await new Harness(o => o.WithAllErrors = true).PageAsync(null, c => c.Inertia().WithErrors(errors));
        JsonAssert.Equal("""{"name":["Required","Too short"],"email":["Invalid"]}""", all["props"]!["errors"]);
    }

    [Fact]
    public async Task Error_bag_header_nests_the_default_bag()
    {
        var page = await new Harness().PageAsync(null, c => c
            .WithHeader(InertiaHeaders.ErrorBag, "createUser")
            .Inertia().WithErrors(new Dictionary<string, string> { ["name"] = "Required" }));
        JsonAssert.Equal("""{"createUser":{"name":"Required"}}""", page["props"]!["errors"]);
    }

    [Fact]
    public void Errors_resolver_bags()
    {
        Dictionary<string, Dictionary<string, string[]>> Bags(params string[] names) =>
            names.ToDictionary(n => n, n => new Dictionary<string, string[]> { ["field"] = [$"{n} 1", $"{n} 2"], ["empty"] = [] });

        static string Json(InertiaProps props) => JsonSerializer.Serialize(props, InertiaJsonContext.Default.InertiaProps);

        Assert.Equal("{}", Json(ErrorsResolver.Resolve(null, false, null)));
        Assert.Equal("""{"field":"default 1"}""", Json(ErrorsResolver.Resolve(Bags("default"), false, null)));
        Assert.Equal("""{"field":["default 1","default 2"]}""", Json(ErrorsResolver.Resolve(Bags("default"), true, null)));
        Assert.Equal("""{"bag":{"field":"default 1"}}""", Json(ErrorsResolver.Resolve(Bags("default", "login"), false, "bag")));
        Assert.Equal("""{"field":"default 1"}""", Json(ErrorsResolver.Resolve(Bags("login", "default"), false, null)));
        Assert.Equal("""{"login":{"field":"login 1"},"register":{"field":"register 1"}}""", Json(ErrorsResolver.Resolve(Bags("login", "register"), false, "ignored")));
    }

    [Fact]
    public async Task Feature_errors_merge_per_bag()
    {
        var page = await new Harness().PageAsync(null, c => c.Inertia()
            .WithErrors(new Dictionary<string, string> { ["a"] = "1" }, "login")
            .WithErrors(new Dictionary<string, string[]> { ["b"] = ["2"] }, "login")
            .WithErrors(new Dictionary<string, string> { ["c"] = "3" }, "register"));
        JsonAssert.Equal("""{"login":{"a":"1","b":"2"},"register":{"c":"3"}}""", page["props"]!["errors"]);
    }

    [Fact]
    public async Task Big_integers_are_wrapped_at_the_boundaries_of_every_integer_type()
    {
        var harness = new Harness(o => o.PreserveBigIntegers = true);
        var page = await harness.PageAsync(
            new InertiaProps
            {
                ["safe"] = 42L,
                ["max"] = 9007199254740991L,
                ["min"] = -9007199254740991L,
                ["over"] = 9007199254740992L,
                ["under"] = -9007199254740992L,
                ["longMin"] = long.MinValue,
                ["ulongSafe"] = 9007199254740991UL,
                ["ulongMax"] = ulong.MaxValue,
                ["int128"] = (Int128)5,
                ["int128Big"] = Int128.MinValue,
                ["uint128Big"] = UInt128.MaxValue,
                ["bigInteger"] = BigInteger.Pow(10, 30),
                ["bigIntegerSmall"] = new BigInteger(-7),
                ["int"] = int.MaxValue,
                ["typed"] = new BigNumbers(9007199254740992L, 1UL, 2, 3, 4, null, [1L, 9007199254740993L]),
                ["lazy"] = Inertia.Prop(() => (long?)9007199254740992L),
            },
            c => c.AsInertia().Inertia().Flash("id", 9007199254740992L));

        JsonAssert.Equal(
            """
            {
              "errors": {},
              "safe": 42, "max": 9007199254740991, "min": -9007199254740991,
              "over": {"$bigint":"9007199254740992"}, "under": {"$bigint":"-9007199254740992"},
              "longMin": {"$bigint":"-9223372036854775808"},
              "ulongSafe": 9007199254740991, "ulongMax": {"$bigint":"18446744073709551615"},
              "int128": 5, "int128Big": {"$bigint":"-170141183460469231731687303715884105728"},
              "uint128Big": {"$bigint":"340282366920938463463374607431768211455"},
              "bigInteger": {"$bigint":"1000000000000000000000000000000"}, "bigIntegerSmall": -7,
              "int": 2147483647,
              "typed": {"long":{"$bigint":"9007199254740992"},"uLong":1,"int128":2,"uInt128":3,"big":4,"nullable":null,"list":[1,{"$bigint":"9007199254740993"}]},
              "lazy": {"$bigint":"9007199254740992"}
            }
            """,
            page["props"]);
        JsonAssert.Equal("""{"id":{"$bigint":"9007199254740992"}}""", page["flash"]);
        Assert.True((bool)page["preserveBigIntegers"]!);
    }

    [Fact]
    public async Task Big_integers_are_plain_numbers_when_disabled()
    {
        var page = await new Harness().PageAsync(new InertiaProps { ["big"] = 900719925474099988L });
        Assert.Equal(900719925474099988L, (long)page["props"]!["big"]!);
        JsonAssert.Missing(page, "preserveBigIntegers");
    }

    [Fact]
    public async Task Html_embedded_json_cannot_break_out_of_the_script_element()
    {
        var corpus = new[]
        {
            "</script><script>alert(1)</script>", "<!--", "-->", "<![CDATA[", "&amp;", "'single'", "\"double\"", "a/b", "</", "<>&",
            ((char)0x2028).ToString(), ((char)0x2029).ToString(), "café", "\U0001F600", "+ADw-", "`tick`",
        };
        var harness = new Harness(o => o.RootElementId = "app");
        var context = harness.Context("/</script>?q=</script>");
        context.Inertia().Flash("</script>", "</script>").Share("<!--key", "x");
        var html = await Harness.ExecuteAsync(context, Inertia.Render("</script>", new InertiaProps { ["corpus"] = corpus, ["</script>"] = 1 }));

        var json = Harness.ExtractPageJson(html);
        Assert.DoesNotContain('<', json);
        Assert.DoesNotContain('>', json);
        Assert.DoesNotContain('&', json);
        Assert.DoesNotContain('\'', json);
        Assert.DoesNotContain((char)0x2028, json);
        Assert.DoesNotContain((char)0x2029, json);
        Assert.Equal(1, CountOf(html, "</script>"));

        var page = JsonNode.Parse(json)!;
        Assert.Equal(corpus, page["props"]!["corpus"]!.AsArray().Select(n => (string)n!));
        Assert.Equal("</script>", (string?)page["component"]);
        Assert.Equal("</script>", (string?)page["flash"]!["</script>"]);
        Assert.Equal(1, (int)page["props"]!["</script>"]!);
        Assert.StartsWith("/%3C/script%3E", (string?)page["url"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Compact_html_page_json_escapes_only_the_less_than_sign_and_stays_closed()
    {
        var corpus = new[] { "</script><script>alert(1)</script>", "<!--", "-->", "&amp;", "'single'", "\"double\"", "a/b", "+x", "café" };
        var harness = new Harness(o => o.CompactHtmlPageJson = true);
        var context = harness.Context("/</script>");
        var html = await Harness.ExecuteAsync(context, Inertia.Render("</script>", new InertiaProps { ["corpus"] = corpus, ["</script>"] = 1 }));

        var json = Harness.ExtractPageJson(html);
        // Without '<' the script data can hold neither "</script" nor "<!--"; the other characters are written as JSON allows.
        Assert.DoesNotContain('<', json);
        Assert.Equal(1, CountOf(html, "</script>"));
        Assert.Contains("a/b", json, StringComparison.Ordinal);
        Assert.Contains("+x", json, StringComparison.Ordinal);
        var page = JsonNode.Parse(json)!;
        Assert.Equal(corpus, page["props"]!["corpus"]!.AsArray().Select(n => (string)n!));
        Assert.Equal("</script>", (string?)page["component"]);
    }

    [Fact]
    public async Task Html_embedding_stays_safe_with_a_relaxed_app_encoder()
    {
        var harness = new Harness(configureServices: s => s.PostConfigure<Microsoft.AspNetCore.Http.Json.JsonOptions>(
            o => o.SerializerOptions.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping));
        var context = harness.Context();
        context.Inertia().Flash("dto", new BreakoutDto());
        var html = await Harness.ExecuteAsync(context, Inertia.Render("Page", new InertiaProps
        {
            ["dto"] = new BreakoutDto(),
            ["list"] = new List<BreakoutDto> { new() },
            ["text"] = "</script><!--",
        }));

        var json = Harness.ExtractPageJson(html);
        Assert.DoesNotContain('<', json);
        Assert.Equal(1, CountOf(html, "</script>"));
        var page = JsonNode.Parse(json)!;
        Assert.Equal("x", (string?)page["props"]!["dto"]!["</script><!--"]);
        Assert.Equal("x", (string?)page["props"]!["list"]![0]!["</script><!--"]);
        Assert.Equal("x", (string?)page["flash"]!["dto"]!["</script><!--"]);
        Assert.Equal("</script><!--", (string?)page["props"]!["text"]);
    }

    [Fact]
    public async Task Raw_converter_output_is_safe_for_HTML_and_round_trips_as_JSON()
    {
        var harness = new Harness();
        var props = new InertiaProps { ["raw"] = new RawJsonValue() };
        var html = await Harness.ExecuteAsync(harness.Context(), Inertia.Render("Page", props));
        var json = Harness.ExtractPageJson(html);
        Assert.DoesNotContain('<', json);
        Assert.Equal(1, CountOf(html, "</script>"));
        Assert.Equal("<label>", (string?)JsonNode.Parse(json)!["props"]!["raw"]!["<tag>"]);
        Assert.Equal("<label>", (string?)(await harness.PageAsync(props))["props"]!["raw"]!["<tag>"]);
    }

    [System.Text.Json.Serialization.JsonConverter(typeof(RawJsonConverter))]
    private sealed record RawJsonValue;

    private sealed class RawJsonConverter : System.Text.Json.Serialization.JsonConverter<RawJsonValue>
    {
        public override RawJsonValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, RawJsonValue value, JsonSerializerOptions options) =>
            writer.WriteRawValue("""{"<tag>":"<label>"}""");
    }

    public sealed class BreakoutDto
    {
        [System.Text.Json.Serialization.JsonPropertyName("</script><!--")]
        public string Value { get; init; } = "x";
    }

    [Fact]
    public async Task The_page_buffer_starts_at_the_recent_size_of_the_component()
    {
        var harness = new Harness();
        var writer = harness.Services.GetRequiredService<InertiaPageWriter>();
        Assert.Equal(4096, writer.InitialCapacity("Big"));

        await harness.PageAsync(new InertiaProps { ["text"] = new string('x', 100_000) }, component: "Big");
        var grown = writer.InitialCapacity("Big");
        Assert.InRange(grown, 100_000 + 12_500, 100_000 + 12_700);

        // Smaller renders shrink the hint gradually; other components are unaffected.
        await harness.PageAsync(new InertiaProps { ["text"] = "small" }, component: "Big");
        Assert.InRange(writer.InitialCapacity("Big"), 4096, grown - 1);
        Assert.True(writer.InitialCapacity("Big") > grown / 2);
        await harness.PageAsync(null, component: "Small");
        Assert.Equal(4096, writer.InitialCapacity("Small"));
    }

    [Fact]
    public async Task Buffer_headroom_keeps_poolable_pages_in_the_pool_and_reserves_the_last_block()
    {
        var harness = new Harness();
        var writer = harness.Services.GetRequiredService<InertiaPageWriter>();
        var max = PooledBufferWriter.MaxPooledLength;
        var values = Enumerable.Repeat(new string('x', 1024), 930).ToArray();
        await harness.PageAsync(new InertiaProps { ["values"] = values }, c => c.AsInertia(), component: "Poolable");
        Assert.Equal(max, writer.InitialCapacity("Poolable"));

        await harness.PageAsync(new InertiaProps { ["text"] = new string('x', max - 2048) }, c => c.AsInertia(), component: "NearLimit");
        Assert.True(writer.InitialCapacity("NearLimit") > max);
    }

    [Fact]
    public async Task Full_and_partial_renders_keep_independent_buffer_sizes()
    {
        const string component = "Mixed";
        var harness = new Harness();
        var writer = harness.Services.GetRequiredService<InertiaPageWriter>();
        var props = new InertiaProps { ["large"] = new string('x', 2 * 1024 * 1024), ["small"] = 7 };

        await harness.PageAsync(props, c => c.AsInertia(), component);
        var fullCapacity = writer.InitialCapacity(component);
        Assert.True(fullCapacity > 2 * 1024 * 1024);
        Assert.Equal(4096, writer.InitialCapacity(component, partial: true));

        var partial = await harness.PageAsync(props, c => c.AsPartial(only: "small", component: component), component);
        Assert.Equal(7, (int)partial["props"]!["small"]!);
        JsonAssert.Missing(partial["props"]!, "large");
        Assert.Equal(4096, writer.InitialCapacity(component, partial: true));
        Assert.Equal(fullCapacity, writer.InitialCapacity(component));

        await harness.PageAsync(props, c => c.AsPartial(only: "large", component: component), component);
        Assert.True(writer.InitialCapacity(component, partial: true) > 2 * 1024 * 1024);
    }

    [Fact]
    public async Task An_oversized_hint_is_allocated_only_when_the_page_needs_it_and_bytes_are_unchanged()
    {
        const string component = "Sequence";
        var harness = new Harness();
        var writer = harness.Services.GetRequiredService<InertiaPageWriter>();
        var large = new InertiaProps { ["data"] = Enumerable.Repeat(new string('x', 1024), 2048).ToArray() };
        var small = new InertiaProps { ["text"] = "</script> Zoë 日本語 🚀 \"q\" \\", ["many"] = Enumerable.Range(0, 50).Select(i => $"<{i}>").ToArray() };
        var huge = new InertiaProps { ["one"] = string.Concat(Enumerable.Repeat("é<🚀", 300_000)) };
        async Task<string> Json(Harness on, InertiaProps props) => Harness.Body(await Run(on, props, c => c.AsInertia()));
        async Task<string> Html(Harness on, InertiaProps props) => Harness.Body(await Run(on, props, null));
        async Task<HttpContext> Run(Harness on, InertiaProps props, Action<HttpContext>? arrange)
        {
            var context = on.Context("/seq");
            arrange?.Invoke(context);
            await Inertia.Render(component, props).ExecuteAsync(context);
            return context;
        }

        var fresh = new Harness();
        var expected = new[] { await Json(fresh, small), await Html(fresh, small), await Json(fresh, huge), await Html(fresh, huge) };
        foreach (var props in new[] { large, small, large, huge, small })
            await Json(harness, props);
        Assert.True(writer.InitialCapacity(component) > PooledBufferWriter.MaxPooledLength);

        // A small page after a large one starts in a pooled block instead of allocating the large hint.
        var context = harness.Context("/seq").AsInertia();
        var request = new InertiaRequest(context.Request.Headers);
        (await writer.WritePageAsync(context, component, small, request, htmlSafe: false)).Dispose(); // warm the pooled block
        await Json(harness, large);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var task = writer.WritePageAsync(context, component, small, request, htmlSafe: false);
        Assert.True(task.IsCompletedSuccessfully);
        (await task).Dispose();
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 64 * 1024);

        await Json(harness, large);
        Assert.Equal(expected[0], await Json(harness, small));
        await Json(harness, large);
        Assert.Equal(expected[1], await Html(harness, small));
        await Json(harness, large);
        Assert.Equal(expected[2], await Json(harness, huge));
        Assert.Equal(expected[3], await Html(harness, huge));
    }

    [Fact]
    public async Task A_converter_failure_or_cancellation_with_an_oversized_hint_leaves_no_partial_page()
    {
        const string component = "Failing";
        var harness = new Harness();
        var writer = harness.Services.GetRequiredService<InertiaPageWriter>();
        var large = new InertiaProps { ["data"] = new string('x', 2 * 1024 * 1024) };
        await harness.PageAsync(large, c => c.AsInertia(), component);
        Assert.True(writer.InitialCapacity(component) > PooledBufferWriter.MaxPooledLength);

        var failing = harness.Context().AsInertia();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Inertia.Render(component, new InertiaProps { ["fill"] = new string('y', 20_000), ["bad"] = new ThrowingValue() }).ExecuteAsync(failing));
        Assert.Equal(0, ((MemoryStream)failing.Response.Body).Length);

        using var cancel = new CancellationTokenSource();
        var cancelled = harness.Context().AsInertia();
        cancelled.RequestAborted = cancel.Token;
        var render = Inertia.Render(component, new InertiaProps
        {
            ["fill"] = new string('y', 20_000),
            ["slow"] = Inertia.Prop(async ct => { await Task.Delay(Timeout.Infinite, ct); return 1; }),
        }).ExecuteAsync(cancelled);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => render);
        Assert.Equal(0, ((MemoryStream)cancelled.Response.Body).Length);

        var page = await harness.PageAsync(new InertiaProps { ["ok"] = 1 }, c => c.AsInertia(), component);
        Assert.Equal(1, (int)page["props"]!["ok"]!);
    }

    [System.Text.Json.Serialization.JsonConverter(typeof(ThrowingConverter))]
    private sealed record ThrowingValue;

    private sealed class ThrowingConverter : System.Text.Json.Serialization.JsonConverter<ThrowingValue>
    {
        public override ThrowingValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, ThrowingValue value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(new string('z', 10_000));
            throw new InvalidOperationException("converter failed");
        }
    }

    [Fact]
    public async Task Json_responses_keep_the_app_encoder()
    {
        var page = await new Harness().PageAsync(new InertiaProps { ["path"] = "a/b" }, c => c.AsInertia());
        Assert.Equal("a/b", (string?)page["props"]!["path"]);
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
