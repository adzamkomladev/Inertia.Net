using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection;
using System.Runtime;
using System.Security.Cryptography;
using System.Text.Json;
using Inertia.Net;
using Inertia.Net.Tests;
using StackExchange.Redis;

if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
var arm = args[0];
var width = int.Parse(args[1]);
var round = int.Parse(args[2]);
using var redis = Process.GetProcessById(int.Parse(args[3]));
using var app = Process.GetCurrentProcess();
using var connection = await ConnectionMultiplexer.ConnectAsync($"127.0.0.1:{args[4]}");
var db = connection.GetDatabase();
const string Key = "lease:prop";

// Bind once, outside measurement, without extending the shipping friend list.
var store = typeof(InertiaRedisCacheOptions).Assembly.GetType("Inertia.Net.RedisInertiaCacheStore", true)!;
const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic;
var encode = store.GetMethod("Encode", Flags, [typeof(byte[]), typeof(int?)])!
    .CreateDelegate<Func<byte[], int?, byte[]>>();
var decode = store.GetMethod("Decode", Flags, [typeof(ReadOnlySpan<byte>)])!
    .CreateDelegate<Func<ReadOnlySpan<byte>, byte[]?>>();
var entry = Fixture(out var expected);
var encoded = encode(entry, 1024);
if (encoded[0] != 1 || encoded.Length >= entry.Length ||
    BinaryPrimitives.ReadInt32LittleEndian(encoded.AsSpan(1)) != entry.Length ||
    !await db.StringSetAsync(Key, encoded)) throw new InvalidDataException();

var sinks = Enumerable.Range(0, width).Select(_ => new Sink(expected)).ToArray();
var local = new byte[width][];
await Run(3);
foreach (var sink in sinks) sink.Writes = 0;
var baseline = Snapshot();
var collections = Enumerable.Range(0, 3).Select(GC.CollectionCount).ToArray();
var pause = GC.GetTotalPauseDuration();
var cpu = app.TotalProcessorTime;
var redisCpu = redis.TotalProcessorTime;
var allocated = GC.GetTotalAllocatedBytes(true);
var start = Stopwatch.GetTimestamp();
var counts = await Run(30);
var elapsed = Stopwatch.GetElapsedTime(start);
allocated = GC.GetTotalAllocatedBytes(true) - allocated;
cpu = app.TotalProcessorTime - cpu;
redisCpu = redis.TotalProcessorTime - redisCpu;
pause = GC.GetTotalPauseDuration() - pause;
for (var i = 0; i < collections.Length; i++) collections[i] = GC.CollectionCount(i) - collections[i];
var endBytes = GC.GetTotalMemory(false);
await Task.Delay(5000);
var idleBytes = GC.GetTotalMemory(false);
var idle = Snapshot();
for (var i = 0; i < width; i++)
{
    if (counts[i] == 0 || counts[i] != sinks[i].Writes ||
        (arm == "owned" && !entry.AsSpan().SequenceEqual(local[i]))) throw new InvalidDataException();
}
Array.Clear(local);
var released = Snapshot();
Console.WriteLine(JsonSerializer.Serialize(new
{
    round, width, arm, trial = Guid.NewGuid(), runtime = Environment.Version.ToString(),
    serverGC = GCSettings.IsServerGC, processors = Environment.ProcessorCount,
    appMask = (long)app.ProcessorAffinity, redisMask = (long)redis.ProcessorAffinity,
    jsonBytes = expected.Length, entryBytes = entry.Length, redisBytes = encoded.Length,
    sha256 = Convert.ToHexString(SHA256.HashData(expected.Span)),
    seconds = elapsed.TotalSeconds, counts, writes = sinks.Sum(s => s.Writes),
    allocated, cpuMs = cpu.TotalMilliseconds, redisCpuMs = redisCpu.TotalMilliseconds,
    collections, pauseMs = pause.TotalMilliseconds, baseline, endBytes, idleBytes, idle, released
}));
GC.KeepAlive(local);
GC.KeepAlive(entry);
GC.KeepAlive(encoded);
GC.KeepAlive(sinks);

Task<long[]> Run(int seconds)
{
    var deadline = Stopwatch.GetTimestamp() + seconds * Stopwatch.Frequency;
    return Task.WhenAll(Enumerable.Range(0, width).Select(i => Worker(i, deadline)));
}

async Task<long> Worker(int index, long deadline)
{
    long count = 0;
    var sink = sinks[index];
    while (Stopwatch.GetTimestamp() < deadline)
    {
        var reply = (ReadOnlyMemory<byte>)await db.StringGetAsync(Key);
        if (reply.Length != encoded.Length || reply.Span[0] != 1) throw new InvalidDataException();
        byte[] bytes;
        if (arm == "ordinary")
        {
            bytes = decode(reply.Span) ?? throw new InvalidDataException();
        }
        else
        {
            var length = BinaryPrimitives.ReadInt32LittleEndian(reply.Span[1..]);
            using var lease = DecodedCacheLease.DecodeBrotli(reply.Span[5..], length) ?? throw new InvalidDataException();
            if (arm == "leased")
            {
                if (!await lease.WritePropAsync(sink, 0, default)) throw new InvalidDataException();
                count++;
                continue;
            }
            if (arm != "owned") throw new ArgumentException(arm);
            bytes = local[index] = lease.Copy();
        }
        if (!CacheEntry.TryReadProp(bytes, 0, out var prop) || prop.IsStale) throw new InvalidDataException();
        await sink.WriteAsync(prop.Json);
        count++;
    }
    return count;
}

static byte[] Fixture(out ReadOnlyMemory<byte> expected)
{
    using var buffer = new PooledBufferWriter();
    CacheEntry.BeginProp(buffer, null);
    using (var json = new Utf8JsonWriter(buffer))
    {
        json.WriteStartArray();
        for (var i = 0; i < 2048; i++)
        {
            json.WriteStartObject();
            json.WriteNumber("id", i);
            json.WriteString("name", $"Item {i:D4}");
            json.WriteBoolean("available", i % 3 != 0);
            json.WriteNumber("quantity", i % 61);
            json.WriteEndObject();
        }
        json.WriteEndArray();
    }
    var entry = CacheEntry.EndProp(buffer, null, 0, 100, 200, [InertiaCacheTags.Props], out var prop);
    expected = prop.Json;
    return entry;
}

static object Snapshot()
{
    GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
    var info = GC.GetGCMemoryInfo();
    var loh = info.GenerationInfo[3];
    return new
    {
        live = info.HeapSizeBytes - info.FragmentedBytes,
        lohLive = loh.SizeAfterBytes - loh.FragmentationAfterBytes,
        lohSize = loh.SizeAfterBytes, committed = info.TotalCommittedBytes
    };
}

sealed class Sink(ReadOnlyMemory<byte> expected) : MemoryStream
{
    public long Writes { get; set; }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        if (!expected.Span.SequenceEqual(buffer.Span)) throw new InvalidDataException();
        Writes++;
    }
}
