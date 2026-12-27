using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Inertia.Net;

if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
const int workers = 6, keysPerWorker = 4096, budget = 2 << 20, cap = 1536;
const int batches = 20, batchSize = 100;
var shift = args[0] == "shift";
var cost = args[1] is "cost" or "overhead";
var capped = args[1] is "cost" or "count";
var seconds = int.Parse(args[2]);
var idleSeconds = seconds == 30 ? 5 : 1;
var length = shift ? 1024 : 512;
using var events = new Contention();
using var process = Process.GetCurrentProcess();
Run(1, false);
var result = Run(seconds, true);
Thread.Sleep(idleSeconds * 1000);
var releasedHeap = LiveHeap();
Console.WriteLine(JsonSerializer.Serialize(new
{
    runtime = Environment.Version.ToString(), pid = Environment.ProcessId,
    processors = Environment.ProcessorCount, affinity = (long)process.ProcessorAffinity,
    adapter = typeof(IInertiaCacheStore).Assembly.GetName().Version!.ToString(),
    shift, cost, capped, seconds, idleSeconds, length, budget, result, releasedHeap
}));

// Return only scalars so the second heap sample excludes the store and DI graph.
[MethodImpl(MethodImplOptions.NoInlining)]
object Run(int duration, bool measure)
{
    var builder = WebApplication.CreateBuilder();
    builder.Services.AddInertia(o =>
    {
        o.Props.CacheMaxBytes = budget;
        if (cost || capped)
        {
#if K6
            if (capped) o.Props.CacheMaxEntries = cap;
            o.Props.CacheAccountForOverhead = cost;
#else
            throw new InvalidOperationException();
#endif
        }
    });
    using var app = builder.Build();
    var store = app.Services.GetRequiredService<IInertiaCacheStore>();
    using var ready = new CountdownEvent(workers);
    using var start = new ManualResetEventSlim();
    var hits = new int[workers];
    var repeats = new int[workers];
    var late = new int[workers];
    var clock = new Stopwatch();
    var threads = Enumerable.Range(0, workers).Select(worker => new Thread(() =>
    {
        var seen = new bool[keysPerWorker];
        var expected = new byte[length];
        ready.Signal();
        start.Wait();
        for (int batch = 0; batch < duration * batches; batch++)
        {
            var due = batch * 50;
            var delay = due - (int)clock.ElapsedMilliseconds;
            if (delay > 0) Thread.Sleep(delay);
            if (clock.ElapsedMilliseconds >= due + 50) late[worker]++;
            var offset = shift ? batch / 10 % 8 * 128 : 0;
            for (int i = 0; i < batchSize; i++)
            {
                var n = batch * batchSize + i;
                var index = n % 5 == 4 ? 1024 + n / 5 % 3072 : offset + (n - n / 5) % 128;
                var id = worker * keysPerWorker + index;
                var key = Key(id);
                var value = store.GetAsync(key, default).GetAwaiter().GetResult();
                if (value is null)
                {
                    if (seen[index]) repeats[worker]++;
                    var bytes = new byte[length];
                    Fill(bytes, id);
                    var options = new InertiaCacheEntryOptions(TimeSpan.FromHours(1),
                        [InertiaCacheTags.Props, $"group:{id % 64:D2}"]);
                    store.SetAsync(key, bytes, options, default).GetAwaiter().GetResult();
                }
                else
                {
                    Check(value, id, expected);
                    hits[worker]++;
                }
                seen[index] = true;
            }
        }
    })).ToArray();
    foreach (var t in threads) t.Start();
    ready.Wait();
    var allocated = GC.GetTotalAllocatedBytes(true);
    var pause = GC.GetTotalPauseDuration();
    var cpu = process.TotalProcessorTime;
    var before = events.Sample();
    clock.Start();
    start.Set();
    foreach (var t in threads) t.Join();
    while (clock.ElapsedMilliseconds < duration * 1000) Thread.Sleep(1);
    clock.Stop();
    var after = events.Sample();
    var cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
    var pauseMs = (GC.GetTotalPauseDuration() - pause).TotalMilliseconds;
    var allocatedBytes = GC.GetTotalAllocatedBytes(true) - allocated;
    if (!measure) return 0;

    Thread.Sleep(idleSeconds * 1000);
    process.Refresh();
    var idleRss = process.WorkingSet64;
    var idleHeap = LiveHeap();
    var entries = 0;
    var scratch = new byte[length];
    for (int id = 0; id < workers * keysPerWorker; id++)
    {
        if (store.GetAsync(Key(id), default).GetAwaiter().GetResult() is not { } value) continue;
        Check(value, id, scratch);
        entries++;
    }
    var charge = length + (cost ? 320 + 2 * Key(0).Value.Length + 160
        + 2 * 96 + 2 * (InertiaCacheTags.Props.Length + "group:00".Length) : 0);
    if (entries == 0 || entries * charge > budget || capped && entries > cap)
        throw new InvalidOperationException("Invalid idle capacity");
    return new
    {
        hits = hits.Sum(), repeats = repeats.Sum(), late = late.Sum(),
        operations = duration * batches * batchSize * workers, elapsedMs = clock.Elapsed.TotalMilliseconds,
        waits = after.Count - before.Count, waitNs = after.Ns - before.Ns,
        allocatedBytes, pauseMs, cpuMs, idleRss, idleHeap, entries, charge
    };
}

static long LiveHeap()
{
    GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
    GC.WaitForPendingFinalizers();
    GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
    var info = GC.GetGCMemoryInfo(GCKind.FullBlocking);
    return info.HeapSizeBytes - info.FragmentedBytes;
}

static InertiaCacheKey Key(int id) => new(InertiaCacheEntryKind.Prop, $"key:{id:D5}");

static void Fill(byte[] bytes, int id)
{
    bytes.AsSpan().Fill((byte)(id + 1));
    BitConverter.TryWriteBytes(bytes, id);
}

static void Check(byte[] value, int id, byte[] expected)
{
    Fill(expected, id);
    if (!value.AsSpan().SequenceEqual(expected)) throw new InvalidDataException($"Wrong value for {id}");
}

sealed class Contention : EventListener
{
    private long _count, _ns;

    internal (long Count, long Ns) Sample() => (Interlocked.Read(ref _count), Interlocked.Read(ref _ns));

    protected override void OnEventSourceCreated(EventSource source)
    {
        if (source.Name == "Microsoft-Windows-DotNETRuntime")
            EnableEvents(source, EventLevel.Informational, (EventKeywords)0x4000);
    }

    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        if (e.EventId != 91 || e.Payload?[2] is not double durationNs) return;
        Interlocked.Add(ref _ns, (long)durationNs);
        Interlocked.Increment(ref _count);
    }
}
