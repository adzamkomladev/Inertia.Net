using System.Text.Json.Nodes;

namespace Inertia.Net.Testing;

public sealed partial class InertiaPage
{
    private string? PropTags { get; init; }

    /// <summary>Reloads selected props with a fresh QUERY body. Supply any required antiforgery header on the client.</summary>
    public async Task<InertiaPage> ReloadQueryAsync(HttpClient client, Func<HttpContent> content, params string[] only)
    {
        ArgumentNullException.ThrowIfNull(content);
        using var body = content();
        using var response = await client.InertiaRequestAsync(HttpMethod.Parse("QUERY"), Url, body, Version, request =>
        {
            request.Headers.Add("X-Inertia-Partial-Component", Component);
            request.Headers.Add("X-Inertia-Partial-Data", string.Join(',', only));
        });
        return await ParseAsync(response);
    }

    /// <summary>Reloads selected props using this page's held values. Inspect Wire for size and omissions.
    /// Use Restored for value assertions and as the base for the next reload. Start with an ordinary page.</summary>
    public async Task<(InertiaPage Wire, InertiaPage Restored)> ReloadHeldAsync(HttpClient client, params string[] only)
    {
        var sent = Tags(PropTags).Where(t => only.Contains(t.Name) && Props.ContainsKey(t.Name))
            .ToDictionary(t => t.Name, t => t.Tag, StringComparer.Ordinal);
        using var response = await client.InertiaGetAsync(Url, Version, request =>
        {
            request.Headers.Add("X-Inertia-Partial-Component", Component);
            request.Headers.Add("X-Inertia-Partial-Data", string.Join(',', only));
            request.Headers.Add("X-Inertia-Held-Props", sent.Count == 0 ? "none" : string.Join(',', sent.Select(p => $"{p.Key}={p.Value}")));
        });
        var wire = await ParseAsync(response);
        if (wire.PropTags is null || wire.Component != Component) return (wire, wire);
        var raw = wire.Raw.DeepClone().AsObject();
        var props = raw["props"]!.AsObject();
        foreach (var (name, tag, changesTo) in Tags(wire.PropTags))
        {
            if (changesTo is null && props.ContainsKey(name)) continue;
            if (!sent.TryGetValue(name, out var previous) || previous != (changesTo ?? tag))
                throw new InertiaAssertionException($"Missing or mismatched held value for [{name}].");
            props[name] = changesTo is null ? Props[name]?.DeepClone() : ApplyRows(Props[name], props[name]);
        }

        return (wire, new InertiaPage(raw, props, wire._originalJson)
        {
            StatusCode = wire.StatusCode, PageJsonBytes = wire.PageJsonBytes, PropTags = wire.ClearHistory ? null : wire.PropTags,
        });
    }

    private static IEnumerable<(string Name, string Tag, string? Base)> Tags(string? header)
    {
        if (header is null) yield break;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in header.Split(','))
        {
            var fields = pair.Split(['=', ':']);
            if (fields.Length is < 2 or > 3 || !seen.Add(fields[0]) || seen.Count > 64 || header.Length > 4096)
                throw new InertiaAssertionException("Invalid Inertia prop tags.");
            yield return (fields[0], fields[1], fields.Length == 3 ? fields[2] : null);
        }
    }

    private static JsonArray ApplyRows(JsonNode? previous, JsonNode? changes)
    {
        if (previous is not JsonArray old || changes is not JsonObject delta ||
            delta["from"] is not JsonArray from || delta["rows"] is not JsonArray rows || from.Count % 2 != 0)
            throw new InertiaAssertionException("Invalid changed rows.");
        var result = new JsonArray();
        var next = 0;
        for (var i = 0; i < from.Count; i += 2)
        {
            var start = (int?)from[i] ?? -2;
            var count = (int?)from[i + 1] ?? 0;
            if (start < -1 || count <= 0 || count > (start == -1 ? rows.Count - next : old.Count - start)
                || count > 2_097_152 - result.Count) throw new InertiaAssertionException("Invalid changed row range.");
            for (var j = 0; j < count; j++) result.Add((start == -1 ? rows[next++] : old[start + j])?.DeepClone());
        }

        if (next != rows.Count) throw new InertiaAssertionException("Unused changed rows.");
        return result;
    }
}
