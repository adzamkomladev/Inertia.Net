using System.Diagnostics;
using System.Text.Json;
using Inertia.Net;
using Inertia.Net.Live.Sse;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

if (args.Length != 1 || args[0] is not ("cache" or "sse" or "paths"))
{
    Console.Error.WriteLine("Usage: Endurance cache|sse|paths");
    return 2;
}

using var process = Process.GetCurrentProcess();
var elapsed = Stopwatch.StartNew();
var scenario = args[0];
Console.WriteLine($"scenario={scenario} runtime={Environment.Version} cpus={Environment.ProcessorCount} server_gc={System.Runtime.GCSettings.IsServerGC}");
Sample("baseline", true);
switch (scenario)
{
    case "cache": await Cache(); break;
    case "sse": await Sse(); break;
    case "paths": await Paths(); break;
}
Console.WriteLine("result=pass");
return 0;

void Sample(string phase, bool collect = false)
{
    var managed = GC.GetTotalMemory(collect);
    process.Refresh();
    Console.WriteLine($"phase={phase} elapsed_ms={elapsed.ElapsedMilliseconds} forced_gc={collect} managed_bytes={managed} rss_bytes={process.WorkingSet64} peak_rss_bytes={process.PeakWorkingSet64}");
}

async Task Idle(object owner)
{
    Sample("idle-start");
    await Task.Delay(TimeSpan.FromSeconds(10));
    Sample("idle-end");
    Sample("idle-collected", true);
    GC.KeepAlive(owner);
}

static void Require(bool condition, string reason)
{
    if (!condition) throw new InvalidOperationException(reason);
}

async Task Cache()
{
    const int keys = 100_000;
    var options = new InertiaOptions();
    options.Props.CacheMaxBytes = 256L << 20;
    options.Props.CacheMaxEntries = keys;
    options.Props.CacheAccountForOverhead = true;
    using var memory = new MemoryCache(new MemoryCacheOptions());
    using var store = new MemoryInertiaCacheStore(memory, Options.Create(options), TimeProvider.System);
    static InertiaCacheKey Key(int i) => new(InertiaCacheEntryKind.Prop, $"prop:{i}");

    for (var i = 0; i < keys; i++)
    {
        var entry = new InertiaCacheEntryOptions(TimeSpan.FromHours(1),
            [$"group:{i % 100}", $"item:{i}", InertiaCacheTags.Props]);
        await store.SetAsync(Key(i), new byte[256], entry, default);
    }
    var admitted = 0;
    for (var i = 0; i < keys; i++)
        if (store.Get(Key(i)) is not null) admitted++;
    Require(admitted == keys, $"Only {admitted} keys admitted");
    Sample("full", true);
    for (var group = 0; group < 100; group++)
        await store.RemoveByTagAsync($"group:{group}", default);
    var remaining = 0;
    for (var i = 0; i < keys; i++)
        if (store.Get(Key(i)) is not null) remaining++;
    Console.WriteLine($"admitted={admitted} remaining={remaining}");
    Require(remaining == 0, "Group invalidation missed entries");
    await Idle(store);
}

async Task Sse()
{
    var transport = new SseLiveConnections();
    await Burst(transport);
    Require(transport.Count == 0, "Streams still registered");
    await Idle(transport);
}

async Task Burst(SseLiveConnections transport)
{
    const int readers = 256, events = 128, budget = 64 * 1024;
    static SseConnection Open(string id) => new(id, ["public:stats"], events) { MaxQueuedBytes = budget };
    var fast = Open("fast");
    transport.Add(fast);
    var slow = Enumerable.Range(0, readers).Select(i => Open($"slow:{i}")).ToArray();
    foreach (var stream in slow) transport.Add(stream);
    var payload = JsonElement.Parse("{\"__inertia\":{\"event\":\"Changed\",\"props\":{\"data\":\"" + new string('x', 4096) + "\"}}}");
    var message = new LiveMessage(new LiveEvent("Changed", LiveChannel.Public("stats")), payload);
    var frameSizes = new int[events];
    for (var i = 0; i < events; i++)
    {
        await transport.DeliverAsync(message);
        if (!fast.Queue.Reader.TryRead(out var data)) throw new InvalidOperationException("Fast reader dropped");
        fast.Dequeued(data.Length);
        frameSizes[i] = data.Length;
    }
    Sample("stalled", true);
    var maxBytes = 0;
    foreach (var stream in slow)
    {
        var bytes = 0;
        var count = 0;
        while (stream.Queue.Reader.TryRead(out var data))
        {
            bytes += data.Length;
            count++;
            stream.Dequeued(data.Length);
        }
        Require(stream.Queue.Reader.Completion.IsCompletedSuccessfully && count > 0 && count < events
            && bytes <= budget && bytes + frameSizes[count] > budget, "Unexpected overflow boundary");
        maxBytes = Math.Max(bytes, maxBytes);
        transport.Remove(stream);
    }
    transport.Remove(fast);
    var resumed = Enumerable.Range(0, readers).Select(i => Open($"resume:{i}")).ToArray();
    var timer = Stopwatch.StartNew();
    Parallel.ForEach(resumed, new ParallelOptions { MaxDegreeOfParallelism = 8 }, stream =>
    {
        Require(transport.Add(stream, fast.Position) && stream.Replay.Length == events, "Replay gap");
    });
    timer.Stop();
    Console.WriteLine($"overflowed={readers} max_queue_bytes={maxBytes} budget_bytes={budget} fast_events={events} resumed={resumed.Length} replay_each={events} reconnect_ms={timer.ElapsedMilliseconds}");
    Sample("reconnected", true);
    foreach (var stream in resumed) transport.Remove(stream);
}

async Task Paths()
{
    const int paths = 10_000, limit = 4;
    using var memory = new MemoryCache(new MemoryCacheOptions());
    using var store = new MemoryInertiaCacheStore(memory, Options.Create(new InertiaOptions()), TimeProvider.System);
    var caching = new InertiaCaching(store, TimeProvider.System, NullLogger<InertiaCaching>.Instance);
    using var services = new ServiceCollection().AddMetrics().AddSingleton(TimeProvider.System)
        .AddSingleton(caching).BuildServiceProvider();
    var origin = new Uri("https://example.test");
    var options = new SsrCacheOptions { AutoPrewarm = true };
    var targets = Enumerable.Range(0, paths)
        .Select(i => new SsrPrewarmScheduler.Target("/", origin, $"/page/{i}", options)).ToArray();
    int active = 0, peak = 0, visits = 0;
    var deadline = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds();
    var scheduler = new SsrPrewarmScheduler(services, targets, limit, async (_, attempt, _) =>
    {
        lock (targets)
        {
            visits++;
            peak = Math.Max(peak, ++active);
        }
        await Task.Yield();
        attempt.Result = "stored";
        attempt.FreshUntil = deadline;
        lock (targets) active--;
    });
    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    var run = scheduler.RunAsync(stop.Token);
    try
    {
        await scheduler.InitialPass.Task.WaitAsync(stop.Token);
        Require(scheduler.GetStatus().All(t => t.Confirmed && t.NextAttempt.HasValue), "Initial scheduling failed");
        Sample("scheduled", true);
        for (var i = 0; i < 10; i++) caching.NotifySsrCleared();
        var pending = scheduler.GetStatus().Count(t => !t.Confirmed && t.NextAttempt.HasValue);
        Console.WriteLine($"visits={visits} peak_visits={peak} limit={limit} clears=10 pending_paths={pending}");
        Require(pending == paths && visits == paths && peak <= limit && active == 0, "Unexpected scheduler state");
        await Idle(scheduler);
        Require(!run.IsCompleted, "Scheduler stopped during idle");
    }
    finally
    {
        stop.Cancel();
        try { await run.WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }
}
