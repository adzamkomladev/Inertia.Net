namespace Inertia.Net.Tests;

public sealed class NestedSelectorTests
{
    [Fact]
    public async Task Sorted_selectors_agree_with_parent_groups_across_sibling_subtrees()
    {
        string[] names = ["a", "a!", "a-", "a0", "A", "α", "ä", "😀"];
        var root = new InertiaProps();
        foreach (var name in names)
        {
            var group = new InertiaProps();
            for (var i = 0; i < 50; i++) group[$"v{i}"] = i;
            root[name] = group;
        }

        var paths = Enumerable.Range(0, 50).Select(i => (Parent: names[i % names.Length], Child: $"v{i}")).ToArray();
        var grouped = paths.ToLookup(p => p.Parent, p => p.Child, StringComparer.Ordinal);
        var only = string.Join(',', paths.Reverse().Select(p => $"root.{p.Parent}.{p.Child}"));
        var page = await new Harness().PageAsync(new InertiaProps { ["root"] = root }, c => c.AsPartial(only));
        foreach (var name in names)
        {
            var actual = page["props"]!["root"]![name]!.AsObject();
            Assert.Equal(grouped[name], actual.Select(p => p.Key));
        }
    }

    [Theory]
    [InlineData(5, true, false)]
    [InlineData(20, false, true)]
    [InlineData(1000, true, false)]
    [InlineData(1000, false, true)]
    [InlineData(1000, true, true)]
    public async Task Nested_parallel_loaders_match_selection_grouped_by_parent(int count, bool include, bool exclude)
    {
        var calls = new int[count];
        var children = new InertiaProps();
        for (var i = 0; i < count; ++i)
        {
            var n = i;
            children[$"item{i}"] = Inertia.Prop(() =>
            {
                Interlocked.Increment(ref calls[n]);
                return Task.FromResult(n);
            }).Parallel();
        }

        var props = new InertiaProps { ["data.items"] = children };
        var only = Enumerable.Range(0, 50).Select(i => $"item{i * 19}").ToHashSet(StringComparer.Ordinal);
        var except = Enumerable.Range(0, 50).Select(i => $"item{i * 13}").ToHashSet(StringComparer.Ordinal);
        static string Header(IEnumerable<string> keys) => string.Join(',', keys.Reverse().Select(k => $"data.items.{k}"));

        var harness = new Harness();
        var page = await harness.PageAsync(props, c => c.AsPartial(include ? Header(only) : null, exclude ? Header(except) : null));
        var items = page["props"]!["data"]!["items"]!.AsObject();
        for (var i = 0; i < count; ++i)
        {
            var key = $"item{i}";
            var selected = (!include || only.Contains(key)) && !(exclude && except.Contains(key));
            Assert.Equal(selected ? 1 : 0, calls[i]);
            Assert.Equal(selected, items.ContainsKey(key));
            if (selected) Assert.Equal(i, (int?)items[key]);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(42)] // 252 selectors: indexed
    public async Task Once_merge_and_live_metadata_of_many_selected_props_follow_the_selection(int selected)
    {
        var props = new InertiaProps();
        for (var i = 0; i < 1000; i++)
        {
            var n = i;
            props[$"once{i}"] = Inertia.Once(() => n);
            props[$"merge{i}"] = Inertia.Merge(new[] { n });
            props[$"live{i}"] = Inertia.Prop(() => n).Live(LiveChannel.Public("orders"), "Changed");
        }

        var keys = Enumerable.Range(0, selected).Select(i => i * 3).SelectMany(i => new[] { $"once{i}", $"merge{i}", $"live{i}" }).ToArray();
        // Selectors under the props, before them in the header: metadata follows the parent selection, not the children.
        var only = string.Join(',', keys.Select(k => k + ".deep").Concat(keys));
        var page = await new Harness().PageAsync(props, c => c.AsPartial(only));
        Assert.Equal(keys.Where(k => k.StartsWith("once", StringComparison.Ordinal)), page["onceProps"]!.AsObject().Select(p => p.Key));
        Assert.Equal(keys.Where(k => k.StartsWith("merge", StringComparison.Ordinal)), page["mergeProps"]!.AsArray().Select(p => (string)p!));
        Assert.Equal(keys.Where(k => k.StartsWith("live", StringComparison.Ordinal)), page["liveProps"]!.AsObject().Select(p => p.Key));
        Assert.Equal(keys.Length, page["props"]!.AsObject().Count(p => p.Key != "errors"));
    }

    [Theory]
    [InlineData("root.a.x,root.a!,root.a0", "root.a.x")]
    [InlineData("root.a,root.a.x,root.a", "root.a!,root.a0")]
    [InlineData("root.array.0.id,root.lazy.x,root.a.x", "root.lazy.y,root.fixed")]
    [InlineData("root.array.1,root.lazy,root.a", "root.array.0.id,root.a.x")]
    [InlineData(null, "root.array.1,root.a,root.a.x")]
    [InlineData(null, "root.lazy.x,root.a0,root.fixed")]
    public async Task Sorted_paths_and_short_scans_emit_identical_values_and_metadata(string? only, string except)
    {
        var harness = new Harness();
        var root = new InertiaProps();
        for (var i = 0; i < 32; ++i) root[$"plain{i}"] = i;
        root["a"] = new InertiaProps { ["x"] = Inertia.Once(() => 1), ["y"] = Inertia.Merge(2) };
        root["a!"] = Inertia.Prop(() => 3).Live(LiveChannel.Public("orders"), "Changed");
        root["a0"] = Inertia.Once(() => 4);
        root["fixed"] = Inertia.Always(5);
        root["array"] = Inertia.Merge(new[] { 6, 7 }).Once();
        root["lazy"] = Inertia.Prop(() => new InertiaProps { ["x"] = Inertia.Once(() => 8), ["y"] = Inertia.Merge(9) });
        var props = new InertiaProps { ["root"] = root };

        static string Pad(string header, int total) => string.Join(',', Enumerable.Range(0, total - header.Split(',').Length)
            .Select(i => $"root.unused{i}").Append(header));
        async Task<string> Render(string? allow, string? deny) =>
            await Harness.ExecuteAsync(harness.Context().AsPartial(allow, deny), Inertia.Render("TestComponent", props));

        var expected = await Render(only, except);
        Assert.Equal(expected, await Render(only is null ? null : Pad(only, 256), Pad(except, 256)));
        Assert.Equal(await Render(only, null), await Render(only, Pad(except, 257)));
        Assert.Equal(expected, await Render(only, except));
    }
}
