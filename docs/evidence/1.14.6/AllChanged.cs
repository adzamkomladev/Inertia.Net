#:property PublishAot=false
using System.Buffers;
using System.Diagnostics;
using System.Runtime.Loader;
using System.Text.Json;

// Run on a quiet machine. Both inputs must be trusted Inertia.Net builds for the current runtime.
if (args.Length != 2) throw new ArgumentException("Supply the baseline and candidate Inertia.Net.dll paths.");
const int pairs = 1200;
const int trials = 3;
var builds = args.Select(path =>
{
    var assembly = new AssemblyLoadContext(path).LoadFromAssemblyPath(Path.GetFullPath(path));
    var compare = assembly.GetType("Inertia.Net.SentLists", throwOnError: true)!
        .GetMethod("TryWriteChanges")!.CreateDelegate<Compare>();
    return (Version: assembly.GetName().Version!.ToString(3), Compare: compare);
}).ToArray();

var output = new ArrayBufferWriter<byte>();
Console.WriteLine("trial,runtime,version,rows,allocated_bytes,median_us,p95_us,p99_us");
foreach (int size in new[] { 20, 1000, 5000 })
{
    var rows = Enumerable.Range(0, size).Select(i => new { id = i, name = $"Example {i}", email = $"user{i}@example.org", active = i % 2 == 0 }).ToArray();
    var old = JsonSerializer.SerializeToUtf8Bytes(rows);
    var current = JsonSerializer.SerializeToUtf8Bytes(rows.Select(row => row with { name = "New name" }));
    var warmup = Stopwatch.StartNew();
    while (warmup.ElapsedMilliseconds < 1200)
        foreach (var build in builds) build.Compare(old, current, output);

    double[][] timings = [new double[pairs], new double[pairs]];
    long[][] bytes = [new long[pairs], new long[pairs]];
    double[][] tails = [new double[trials], new double[trials]];
    for (int trial = 0; trial < trials; trial++)
    {
        for (int i = 0; i < pairs; i++)
        {
            for (int step = 0; step < 2; step++)
            {
                int j = (i + step) % 2; // alternate which build goes first
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                bool delta = builds[j].Compare(old, current, output);
                timings[j][i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                bytes[j][i] = GC.GetAllocatedBytesForCurrentThread() - allocated;
                if (delta || output.WrittenCount != 0) throw new InvalidOperationException("Expected full delivery.");
            }
        }

        for (int j = 0; j < builds.Length; j++)
        {
            Array.Sort(timings[j]);
            Array.Sort(bytes[j]);
            tails[j][trial] = timings[j][pairs * 95 / 100];
            Console.WriteLine(FormattableString.Invariant(
                $"{trial + 1},{Environment.Version},{builds[j].Version},{size},{bytes[j][pairs / 2]},{timings[j][pairs / 2]},{tails[j][trial]},{timings[j][pairs * 99 / 100]}"));
        }
    }

    foreach (var samples in tails) Array.Sort(samples);
    if (tails[1][trials / 2] > 1.05 * tails[0][trials / 2])
    {
        Console.Error.WriteLine($"Median p95 exceeded the 5% tolerance at {size} rows.");
        Environment.ExitCode = 1;
    }
}

delegate bool Compare(ReadOnlySpan<byte> old, ReadOnlySpan<byte> current, IBufferWriter<byte> output);
