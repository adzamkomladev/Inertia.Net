using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Time.Testing;
using static Inertia.Net.Inertia;

namespace Inertia.Net.Tests;

/// <summary>What travels, and when: reloads from old versions, cached deferred props, the early request, and unchanged values.</summary>
public sealed class PropDeliveryTests : IDisposable
{
    private readonly Harness _harness = new();
    private readonly TempRoot _root = new();

    public void Dispose() => _root.Dispose();

    // ---- AnswerReloadsFromOldVersions

    private static async Task<HttpContext> RunAsync(Harness harness, HttpContext context, InertiaResult result)
    {
        var app = new ApplicationBuilder(harness.Services);
        app.UseInertia();
        app.Run(result.ExecuteAsync);
        await app.Build()(context);
        return context;
    }

    [Theory]
    [InlineData(true, "old", false, 200)]
    [InlineData(false, "old", false, 409)]
    [InlineData(true, "", false, 409)] // nothing to give back
    [InlineData(true, "old", true, 409)] // a prefetch is a page to come: it needs the new assets
    public async Task A_reload_from_an_old_version_is_answered_with_its_own_version(bool enabled, string version, bool prefetch, int status)
    {
        var harness = new Harness(o => { o.Version = "new"; o.AnswerReloadsFromOldVersions = enabled; });
        var request = harness.Context("/users").AsPartial("a").WithHeader(InertiaHeaders.Version, version);
        if (prefetch) request.WithHeader("Purpose", "prefetch");
        var context = await RunAsync(harness, request, Render("TestComponent", new InertiaProps { ["a"] = 1 }));

        Assert.Equal(status, context.Response.StatusCode);
        if (status == 200) Assert.Equal("old", (string?)Harness.ParsePage(Harness.Body(context))["version"]);
        else Assert.Equal("/users", context.Response.Headers[InertiaHeaders.Location]);
    }

    [Theory]
    [InlineData(false)] // a full visit
    [InlineData(true)] // a reload whose handler now renders another component
    public async Task Other_requests_from_an_old_version_still_get_the_409_and_run_no_loader(bool partial)
    {
        var changes = 0;
        var loads = 0;
        var harness = new Harness(o =>
        {
            o.Version = "new";
            o.AnswerReloadsFromOldVersions = true;
            o.OnVersionChange = _ => { changes++; return Task.CompletedTask; };
        });
        var request = harness.Context("/users").WithHeader(InertiaHeaders.Version, "old");
        if (partial) request.AsPartial("a", component: "Renamed");
        else request.AsInertia();
        var context = await RunAsync(harness, request, Render("TestComponent", new InertiaProps { ["a"] = Prop(() => ++loads) }));

        Assert.Equal(409, context.Response.StatusCode);
        Assert.Equal("new", context.Response.Headers[InertiaHeaders.Version]);
        Assert.Empty(Harness.Body(context));
        Assert.Equal((1, 0), (changes, loads));
    }

    // ---- SendWhenCached

    [Fact]
    public async Task A_cached_deferred_prop_is_sent_with_the_page_and_a_missing_one_stays_deferred()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var harness = new Harness(timeProvider: time);
        var loads = 0;
        InertiaProps Props() => new()
        {
            ["stats"] = Defer(() => new User($"load {++loads}")).Cache("stats", TimeSpan.FromMinutes(5)).SendWhenCached(),
            ["other"] = Defer(() => 1).Cache("other", TimeSpan.FromMinutes(5)),
        };

        var cold = await harness.PageAsync(Props());
        Assert.Equal(0, loads);
        JsonAssert.Equal("""{"default":["stats","other"]}""", cold["deferredProps"]);

        await harness.PageAsync(Props(), c => c.AsPartial("stats,other"));
        var warm = await harness.PageAsync(Props());
        Assert.Equal("load 1", (string?)warm["props"]!["stats"]!["name"]);
        JsonAssert.Equal("""{"default":["other"]}""", warm["deferredProps"]); // without the call nothing changes
        Assert.Equal(1, loads);

        time.Advance(TimeSpan.FromMinutes(6));
        JsonAssert.Equal("""{"default":["stats","other"]}""", (await harness.PageAsync(Props()))["deferredProps"]);
    }

    [Fact]
    public async Task A_once_prop_the_client_already_has_is_not_sent_again()
    {
        InertiaProps Props() => new() { ["stats"] = Defer(() => 1).Once().Cache("stats", TimeSpan.FromMinutes(5)).SendWhenCached() };
        await _harness.PageAsync(Props(), c => c.AsPartial("stats"));
        var page = await _harness.PageAsync(Props(), c => c.AsInertia().WithHeader(InertiaHeaders.ExceptOnceProps, "stats"));
        JsonAssert.Missing(page["props"], "stats");
        JsonAssert.Missing(page, "deferredProps");
    }

    [Fact]
    public void SendWhenCached_needs_a_cached_deferred_prop()
    {
        Assert.Throws<InvalidOperationException>(() => Defer(() => 1).SendWhenCached());
        Assert.Throws<InvalidOperationException>(() => Prop(() => 1).Cache("a", TimeSpan.FromMinutes(1)).SendWhenCached());
    }

    // ---- FetchDeferredPropsEarly

    [Fact]
    public async Task The_early_script_comes_first_once_with_the_nonce_and_the_groups_the_client_requests()
    {
        _root.Write("app.html", "<head>@inertiaHead@vite(\"src/app.tsx\")</head>@inertia");
        _root.Write("wwwroot/build/.vite/manifest.json", """{ "src/app.tsx": { "file": "assets/app-1.js", "isEntry": true, "css": ["assets/app-1.css"] } }""");
        var harness = new Harness(o => { o.FetchDeferredPropsEarly = true; o.CspNonce = _ => "n1"; o.Version = "</script>"; }, contentRoot: _root.Path);
        var props = new InertiaProps { ["a"] = Defer(() => 1), ["b"] = Defer(() => 2, "slow"), ["c"] = Defer(() => 3), ["d"] = 4 };

        var html = await Harness.ExecuteAsync(harness.Context("/"), Render("Home", props));
        Assert.StartsWith("<head><script nonce=\"n1\">(function(p){", html, StringComparison.Ordinal);
        Assert.Contains("\"groups\":[\"a,c\",\"b\"]})</script>", html, StringComparison.Ordinal);
        Assert.Equal(2, html.Split("__inertiaEarly").Length);
        Assert.DoesNotContain("\"version\":\"</script>", html, StringComparison.Ordinal);

        Assert.DoesNotContain("__inertiaEarly", await Harness.ExecuteAsync(harness.Context("/"), Render("Home", new InertiaProps { ["d"] = 4 })), StringComparison.Ordinal);
        Assert.DoesNotContain("__inertiaEarly", await Harness.ExecuteAsync(harness.Context("/", "POST"), Render("Home", props)), StringComparison.Ordinal);
        Assert.DoesNotContain("__inertiaEarly", await Harness.ExecuteAsync(harness.Context("/").AsInertia(), Render("Home", props)), StringComparison.Ordinal);
    }

    // ---- SkipUnchanged and SendChangedRows

    private async Task<(JsonObject Props, string? Tags, HttpContext Context)> ReloadAsync(InertiaProps props, string held, string? only = "rows",
        Action<HttpContext>? arrange = null, Harness? harness = null)
    {
        var context = (harness ?? _harness).Context();
        context.AsPartial(only).WithHeader(InertiaHeaders.HeldProps, held);
        arrange?.Invoke(context);
        var page = Harness.ParsePage(await Harness.ExecuteAsync(context, Render("TestComponent", props)));
        return (page["props"]!.AsObject(), context.Response.Headers[InertiaHeaders.PropTags], context);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_unchanged_value_is_left_out_of_a_reload_and_a_changed_one_is_sent(bool cached)
    {
        var name = "a";
        InertiaProps Props() => new()
        {
            ["rows"] = cached ? Prop(() => new User(name)).Cache("rows-" + name, TimeSpan.FromMinutes(5)).SkipUnchanged() : Prop(() => new User(name)).SkipUnchanged(),
        };
        var first = await ReloadAsync(Props(), "none");
        JsonAssert.Equal("""{"name":"a","email":null}""", first.Props["rows"]);
        Assert.Contains(InertiaHeaders.HeldProps, first.Context.Response.Headers.Vary.ToString(), StringComparison.Ordinal);

        var second = await ReloadAsync(Props(), first.Tags!);
        JsonAssert.Missing(second.Props, "rows");
        Assert.Equal(first.Tags, second.Tags);

        name = "b";
        var third = await ReloadAsync(Props(), first.Tags!);
        JsonAssert.Equal("""{"name":"b","email":null}""", third.Props["rows"]);
        Assert.NotEqual(first.Tags, third.Tags);
    }

    [Fact]
    public async Task Values_are_sent_whole_when_the_client_could_not_put_them_back()
    {
        InertiaProps Props() => new() { ["rows"] = Prop(() => new User("a")).SkipUnchanged(), ["plain"] = 1 };
        var tags = (await ReloadAsync(Props(), "none")).Tags!;

        // A full visit, a reset, part of the value, and a client without the helper.
        var full = _harness.Context().AsInertia().WithHeader(InertiaHeaders.HeldProps, tags);
        Assert.NotNull(Harness.ParsePage(await Harness.ExecuteAsync(full, Render("TestComponent", Props())))["props"]!["rows"]);
        Assert.Equal(tags, full.Response.Headers[InertiaHeaders.PropTags]);
        Assert.NotNull((await ReloadAsync(Props(), tags, arrange: c => c.WithHeader(InertiaHeaders.Reset, "rows"))).Props["rows"]);
        var part = await ReloadAsync(Props(), tags, only: "rows.name");
        Assert.NotNull(part.Props["rows"]);
        Assert.Null(part.Tags);
        var plain = _harness.Context().AsPartial("rows");
        Assert.NotNull(Harness.ParsePage(await Harness.ExecuteAsync(plain, Render("TestComponent", Props())))["props"]!["rows"]);
        Assert.False(plain.Response.Headers.ContainsKey(InertiaHeaders.PropTags));

        var big = new Harness(o => o.PreserveBigIntegers = true);
        Assert.Null((await ReloadAsync(Props(), tags, harness: big)).Tags);
        // Not named in the header at all: another prop, and a value that holds props of its own.
        Assert.Null((await ReloadAsync(Props(), tags, only: "plain")).Tags);
        var nested = await ReloadAsync(new() { ["rows"] = Prop(() => new Dictionary<string, object?> { ["x"] = Prop(() => 1) }).SkipUnchanged() }, "none");
        JsonAssert.Equal("""{"x":1}""", nested.Props["rows"]);
        Assert.Null(nested.Tags);
    }

    [Fact]
    public async Task A_malformed_held_header_changes_nothing()
    {
        InertiaProps Props() => new() { ["rows"] = Prop(() => new User("a")).SendChangedRows() };
        foreach (var held in new[] { "=", ",,,", "rows", "rows=", "rows==:x", "rows=" + new string('x', 5000), string.Join(',', Enumerable.Range(0, 500).Select(i => $"p{i}=x")) })
        {
            Assert.NotNull((await ReloadAsync(Props(), held)).Props["rows"]);
        }
    }

    [Fact]
    public async Task Changed_rows_are_sent_relative_to_the_list_the_client_holds()
    {
        var names = Enumerable.Range(1, 40).Select(i => $"row number {i}").ToList();
        InertiaProps Props() => new() { ["rows"] = Prop(() => names.Select(n => new User(n)).ToList()).SendChangedRows() };
        var first = await ReloadAsync(Props(), "none");
        JsonAssert.Missing((await ReloadAsync(Props(), first.Tags!)).Props, "rows");

        names.Insert(0, "added"); // prepended
        names[5] = "changed"; // was "row number 5"
        names.RemoveAt(20); // "row number 20"
        var changed = await ReloadAsync(Props(), first.Tags!);
        JsonAssert.Equal("""{"from":[-1,1,0,4,-1,1,5,14,20,20],"rows":[{"name":"added","email":null},{"name":"changed","email":null}]}""", changed.Props["rows"]);
        Assert.EndsWith(":" + first.Tags!["rows=".Length..], changed.Tags, StringComparison.Ordinal);

        // An instance that never sent the old list, and a list that mostly changed, send everything.
        Assert.Equal(40, (await ReloadAsync(Props(), first.Tags!, harness: new Harness())).Props["rows"]!.AsArray().Count);
        names = [.. names.Select(n => n + "!")];
        Assert.Equal(40, (await ReloadAsync(Props(), first.Tags!)).Props["rows"]!.AsArray().Count);
    }

    [Fact]
    public void Changes_always_rebuild_the_new_list()
    {
        var random = new Random(1145);
        var written = 0;
        for (var round = 0; round < 2000; round++)
        {
            var old = Enumerable.Range(0, random.Next(0, 30)).Select(_ => $"value {random.Next(12)}").ToList(); // with duplicates
            var next = old.ToList();
            for (var edit = random.Next(0, 5); edit > 0; edit--)
            {
                var at = random.Next(next.Count + 1);
                switch (random.Next(4))
                {
                    case 0: next.Insert(at, $"new {random.Next(5)}"); break;
                    case 1 when at < next.Count: next.RemoveAt(at); break;
                    case 2 when at < next.Count: next[at] = $"changed {random.Next(5)}"; break;
                    case 3 when at < next.Count: var moved = next[at]; next.RemoveAt(at); next.Insert(random.Next(next.Count + 1), moved); break;
                }
            }

            var json = JsonSerializer.SerializeToUtf8Bytes(next);
            var output = new ArrayBufferWriter<byte>();
            if (!SentLists.TryWriteChanges(JsonSerializer.SerializeToUtf8Bytes(old), json, output)) continue;
            written++;
            Assert.True(output.WrittenCount < json.Length, Encoding.UTF8.GetString(output.WrittenSpan));
            var changes = JsonNode.Parse(output.WrittenSpan)!;
            var (from, rows) = (changes["from"]!.AsArray().Select(n => (int)n!).ToArray(), changes["rows"]!.AsArray().Select(n => (string)n!).ToArray());
            List<string> rebuilt = [];
            var sent = 0;
            for (var i = 0; i < from.Length; i += 2)
            {
                for (var n = 0; n < from[i + 1]; n++) rebuilt.Add(from[i] < 0 ? rows[sent++] : old[from[i] + n]);
            }

            Assert.Equal(next, rebuilt);
        }

        Assert.True(written > 200, $"only {written} rounds wrote changes");
    }

    [Fact]
    public void Merge_props_refuse_both_in_either_order()
    {
        Assert.Throws<InvalidOperationException>(() => Merge(() => 1).SkipUnchanged());
        Assert.Throws<InvalidOperationException>(() => Prop(() => 1).SendChangedRows().Append());
    }
}
