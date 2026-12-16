using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace Inertia.Net.Testing;

public sealed partial class InertiaPage
{
    /// <summary>
    /// Measures this page and one partial request per deferred group, sequentially. Optional counters return the work
    /// for the response just completed (null group for this page), e.g. read and reset a test query interceptor.
    /// </summary>
    public async Task<InertiaVisitReport> MeasureVisitAsync(HttpClient client, Func<string?, int>? queries = null,
        Func<string?, int>? loaders = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        cancellationToken.ThrowIfCancellationRequested();
        var responses = new List<InertiaResponseCost>();
        var seen = new HashSet<(string Name, string Digest)>();
        Measure(this, null);
        foreach (var (group, paths) in DeferredProps)
        {
            var page = await ReloadAsync(client, "X-Inertia-Partial-Data", paths, cancellationToken);
            if (page.Component != Component || page.StatusCode is < 200 or >= 300)
                throw new InertiaAssertionException($"Deferred group [{group}] did not return a successful [{Component}] page.");
            Measure(page, group);
        }
        return new InertiaVisitReport(responses);

        void Measure(InertiaPage page, string? group)
        {
            var sizes = new Dictionary<string, int>(StringComparer.Ordinal);
            var repeated = new List<string>();
            using var document = JsonDocument.Parse(page._originalJson);
            foreach (var prop in document.RootElement.GetProperty("props").EnumerateObject())
            {
                var bytes = JsonMarshal.GetRawUtf8Value(prop.Value);
                sizes[prop.Name] = bytes.Length;
                if (!seen.Add((prop.Name, Convert.ToHexString(SHA256.HashData(bytes))))) repeated.Add(prop.Name);
            }
            responses.Add(new InertiaResponseCost(group, page.PageJsonBytes, sizes, repeated, queries?.Invoke(group), loaders?.Invoke(group)));
        }
    }
}

/// <summary>One response in a visit, without retaining its body or values.</summary>
public sealed class InertiaResponseCost
{
    internal InertiaResponseCost(string? group, int bytes, Dictionary<string, int> sizes, List<string> repeated, int? queries, int? loaders) =>
        (Group, PageJsonBytes, PropJsonBytes, RepeatedProps, Queries, Loaders) = (group, bytes, sizes.AsReadOnly(), repeated.AsReadOnly(), queries, loaders);

    /// <summary>The deferred group, or null for the starting page.</summary>
    public string? Group { get; }
    /// <summary>Original UTF-8 page JSON size.</summary>
    public int PageJsonBytes { get; }
    /// <summary>Original UTF-8 sizes of literal top-level values.</summary>
    public IReadOnlyDictionary<string, int> PropJsonBytes { get; }
    /// <summary>Props with byte-identical values under the same name in an earlier response.</summary>
    public IReadOnlyList<string> RepeatedProps { get; }
    /// <summary>Query count supplied by the test, if measured.</summary>
    public int? Queries { get; }
    /// <summary>Loader count supplied by the test, if measured.</summary>
    public int? Loaders { get; }
}

/// <summary>Payload and work across the starting page and every deferred response.</summary>
public sealed class InertiaVisitReport
{
    internal InertiaVisitReport(List<InertiaResponseCost> responses) => Responses = responses.AsReadOnly();

    /// <summary>The starting page followed by each deferred group.</summary>
    public IReadOnlyList<InertiaResponseCost> Responses { get; }
    /// <summary>Total original UTF-8 JSON bytes, including repeated data and metadata.</summary>
    public long PageJsonBytes => Responses.Sum(r => (long)r.PageJsonBytes);
    /// <summary>Total measured queries, or null without a counter.</summary>
    public long? Queries => Responses[0].Queries is null ? null : Responses.Sum(r => (long?)r.Queries);
    /// <summary>Total measured loaders, or null without a counter.</summary>
    public long? Loaders => Responses[0].Loaders is null ? null : Responses.Sum(r => (long?)r.Loaders);

    /// <summary>Checks the combined JSON budget of the whole visit.</summary>
    public InertiaVisitReport PageJsonAtMost(long maxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);
        if (PageJsonBytes > maxBytes)
            throw new InertiaAssertionException($"Visit exceeds [{maxBytes}] bytes. {this}");
        return this;
    }

    /// <summary>Checks a literal top-level prop's combined JSON bytes, counting each delivery.</summary>
    public InertiaVisitReport PropJsonAtMost(string name, long maxBytes)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);
        var bytes = Responses.Sum(r => (long)r.PropJsonBytes.GetValueOrDefault(name));
        if (bytes == 0) throw new InertiaAssertionException($"Visit has no prop [{name}].");
        if (bytes > maxBytes)
            throw new InertiaAssertionException($"Visit prop [{name}] is [{bytes}] bytes, exceeding [{maxBytes}]. {this}");
        return this;
    }

    /// <summary>Formats the breakdown without printing prop values.</summary>
    public override string ToString() =>
        $"Total: {PageJsonBytes} bytes, queries={Count(Queries)}, loaders={Count(Loaders)}. " +
        string.Join("; ", Responses.Select(r => $"{r.Group ?? "initial"}: {r.PageJsonBytes} bytes, queries={Count(r.Queries)}, loaders={Count(r.Loaders)}, repeated=[{string.Join(", ", r.RepeatedProps)}]"));

    private static string Count(long? count) => count?.ToString(CultureInfo.InvariantCulture) ?? "?";
}
