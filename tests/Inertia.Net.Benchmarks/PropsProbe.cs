using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Inertia.Net.Benchmarks;

/// <summary>
/// Props-writer probe. <c>--props-probe [filter]</c> prints B/op and user-mode instructions per render (min/median/max of 7 rounds, this
/// thread only) for each row; <c>--props-probe check [filter]</c> prints a hash of every row's response body for byte-equality checks
/// between commits. Rows: flat page props, shared × page props, <c>only</c> and <c>except</c> partial reloads, nested <c>only</c>, long
/// strings, async props that yield, 20 props with a 1,000-row list and 256 of 1,000 once props. <c>metrics</c> anywhere in the arguments (or
/// <c>PROPS_METRICS=1</c>) first enables every instrument of the <c>Inertia.Net</c> meter, as <c>AddMeter(InertiaDiagnostics.MeterName)</c>
/// or dotnet-counters do.
/// </summary>
internal static class PropsProbe
{
    private static readonly int WarmupMs = int.TryParse(Environment.GetEnvironmentVariable("PROPS_WARMUP_MS"), out var ms) ? ms : 3000;

    // Async rows resume on other pool threads: they are measured process-wide (allocation, wall time), not with this thread's counters.
    private sealed record Row(string Name, DefaultHttpContext Context, Func<InertiaProps> Props, int Iterations, bool Async = false);

    public static async Task RunAsync(string[] args)
    {
        using var listener = args.Contains("metrics") || Environment.GetEnvironmentVariable("PROPS_METRICS") == "1" ? ListenToMetrics() : null;
        args = [.. args.Where(arg => arg != "metrics")];
        var check = args is ["check", ..];
        var filter = args.Skip(check ? 1 : 0).FirstOrDefault();
        foreach (var row in Rows())
        {
            if (filter is not null && !row.Name.Contains(filter, StringComparison.Ordinal)) continue;
            if (check)
            {
                var body = new MemoryStream();
                row.Context.Response.Body = body;
                await Execute(row);
                Console.WriteLine($"{row.Name}: {Convert.ToHexString(SHA256.HashData(body.ToArray()))[..16]}");
                continue;
            }

            // Warm up for at least a second so tiered compilation has promoted the hot methods before counting.
            var warm = System.Diagnostics.Stopwatch.StartNew();
            while (warm.ElapsedMilliseconds < WarmupMs) await Execute(row);
            if (row.Async)
            {
                var times = new List<double>();
                long total = 0;
                for (var round = 0; round < 7; round++)
                {
                    var allocated = GC.GetTotalAllocatedBytes(true);
                    var started = System.Diagnostics.Stopwatch.GetTimestamp();
                    for (var i = 0; i < row.Iterations; i++) await Execute(row);
                    times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMicroseconds / row.Iterations);
                    if (round == 0) total = (GC.GetTotalAllocatedBytes(true) - allocated) / row.Iterations;
                }

                times.Sort();
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{row.Name}: {total} B/op (process); us/op min {times[0]:F2} median {times[3]:F2} max {times[^1]:F2}"));
                continue;
            }

            using var counter = new HotProbe.InstructionCounter();
            var samples = new List<double>();
            long bytes = 0;
            for (var round = 0; round < 7; round++)
            {
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                var before = counter.Read();
                for (var i = 0; i < row.Iterations; i++) await Execute(row);
                samples.Add((counter.Read() - before) / (double)row.Iterations);
                if (round == 0) bytes = (GC.GetAllocatedBytesForCurrentThread() - allocated) / row.Iterations;
            }

            samples.Sort();
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{row.Name}: {bytes} B/op; instr/op min {samples[0]:F0} median {samples[3]:F0} max {samples[^1]:F0}"));
        }
    }

    /// <summary>A listener on every <c>Inertia.Net</c> instrument whose callbacks do nothing: the cost is the adapter's.</summary>
    internal static System.Diagnostics.Metrics.MeterListener ListenToMetrics()
    {
        var listener = new System.Diagnostics.Metrics.MeterListener
        {
            InstrumentPublished = (instrument, current) =>
            {
                if (instrument.Meter.Name == InertiaDiagnostics.MeterName) current.EnableMeasurementEvents(instrument);
            },
        };
        listener.SetMeasurementEventCallback<long>(static (_, _, _, _) => { });
        listener.SetMeasurementEventCallback<double>(static (_, _, _, _) => { });
        listener.SetMeasurementEventCallback<int>(static (_, _, _, _) => { });
        listener.Start();
        return listener;
    }

    private static Task Execute(Row row)
    {
        row.Context.Response.Headers.Clear();
        return Render(BenchApp.Component, row.Props()).ExecuteAsync(row.Context);
    }

    private static object? Value(int i) => (i % 5) switch
    {
        0 => i,
        1 => "value " + i.ToString(CultureInfo.InvariantCulture),
        2 => i % 2 == 0,
        3 => i * 1.5,
        _ => (long)i << 33,
    };

    private static InertiaProps Flat(int count, string prefix = "p")
    {
        var props = new InertiaProps();
        for (var i = 0; i < count; i++) props[prefix + i.ToString(CultureInfo.InvariantCulture)] = Value(i);
        return props;
    }

    private static int Iterations(int props) => Math.Max(200, 200_000 / Math.Max(1, props));

    private static IEnumerable<Row> Rows()
    {
        var plain = BenchApp.CreateServices();
        var version = BenchApp.Version(plain);
        (string, string) x = (InertiaHeaders.Inertia, "true"), v = (InertiaHeaders.Version, version), c = (InertiaHeaders.PartialComponent, BenchApp.Component);
        var json = BenchApp.CreateContext(plain, "/users", x, v);

        foreach (var n in new[] { 5, 20, 100, 1000 })
        {
            var props = Flat(n);
            yield return new Row($"flat {n}", json, () => props, Iterations(n));
        }

        foreach (var shared in new[] { 3, 10, 30, 64 })
        {
            var services = BenchApp.CreateServices(o =>
            {
                for (var i = 0; i < shared; i++) o.Share("s" + i.ToString(CultureInfo.InvariantCulture), Value(i));
            });
            var context = BenchApp.CreateContext(services, "/users", x, (InertiaHeaders.Version, BenchApp.Version(services)));
            foreach (var n in new[] { 20, 100, 1000 })
            {
                var props = Flat(n);
                yield return new Row($"shared {shared} + page {n}", context, () => props, Iterations(n + shared));
            }
        }

        foreach (var n in new[] { 20, 100, 1000 })
        {
            var props = Flat(n);
            foreach (var only in new[] { 1, 2, 3, 4, 8, 16, 32, 50 })
            {
                if (only > n) continue;
                var keys = string.Join(',', Enumerable.Range(0, only).Select(i => "p" + (i * (n / only)).ToString(CultureInfo.InvariantCulture)));
                var context = BenchApp.CreateContext(plain, "/users", x, v, c, (InertiaHeaders.PartialData, keys));
                yield return new Row($"only {only} of {n}", context, () => props, Iterations(n));
            }

            var except = BenchApp.CreateContext(plain, "/users", x, v, c, (InertiaHeaders.PartialExcept, "p1,p3"));
            yield return new Row($"except 2 of {n}", except, () => props, Iterations(n));
        }

        var nested = new InertiaProps { ["title"] = "Users" };
        for (var i = 0; i < 20; i++) nested["n" + i.ToString(CultureInfo.InvariantCulture)] = Flat(10, "c").ToDictionary(p => p.Key, p => p.Value);
        var nestedContext = BenchApp.CreateContext(plain, "/users", x, v, c, (InertiaHeaders.PartialData, "n3.c1,n7.c4,title"));
        yield return new Row("nested only 3 of 20x10", nestedContext, () => nested, 20_000);

        foreach (var (label, unit) in new[] { ("ascii", "abcdefgh"), ("latin", "àéîõüçñß"), ("emoji", "😀🚀🎉✨") })
        foreach (var kb in new[] { 20, 100, 1024 })
        {
            var builder = new StringBuilder(kb * 1024);
            var unitBytes = Encoding.UTF8.GetByteCount(unit);
            for (var size = 0; size < kb * 1024; size += unitBytes) builder.Append(unit);
            var props = new InertiaProps { ["title"] = "Text", ["body"] = builder.ToString() };
            yield return new Row($"string {label} {kb} KB", json, () => props, Math.Max(50, 20_000 / kb));
        }

        foreach (var n in new[] { 4, 20 })
        {
            yield return new Row($"async yield {n}", json, () =>
            {
                var props = new InertiaProps();
                for (var i = 0; i < n; i++)
                {
                    var index = i;
                    props["a" + i.ToString(CultureInfo.InvariantCulture)] = Prop(async () => { await Task.Yield(); return index; });
                }

                return props;
            }, 5_000, Async: true);
        }

        var rows = Flat(20);
        rows["rows"] = BenchApp.ObjectRows();
        yield return new Row("flat 20 + 1000 rows", json, () => rows, 500);

        var (onceContext, onceProps) = PartialOnceSelectorBenchmarks.Fixture(plain);
        yield return new Row("once 256 of 1000", onceContext, () => onceProps, 500);
    }
}
