// In-process SSE fan-out probe: N subscribers run the real per-connection loop (InertiaLiveSseExtensions.StreamAsync through
// SseFormatter) into a counting Stream; publishes go through IInertiaLive -> LiveBackplaneRelay -> SseLiveConnections.
// usage: LiveProbe <subscribers> <channels> <publishes>   (subscribers spread round-robin over channels; every publish goes to channel 0)
using System.Buffers;
using System.Diagnostics;
using System.Net.ServerSentEvents;
using Inertia.Net;
using Inertia.Net.Live.Sse;
using Microsoft.Extensions.DependencyInjection;

var subscribers = int.Parse(args[0]);
var channels = int.Parse(args[1]);
var publishes = int.Parse(args[2]);
var services = new ServiceCollection().AddLogging();
services.AddInertiaLive().AddSse();
await using var sp = services.BuildServiceProvider();
var live = sp.GetRequiredService<IInertiaLive>();
var registry = sp.GetRequiredService<SseLiveConnections>();
using var stop = new CancellationTokenSource();
var streams = new CountingStream[subscribers];
var tasks = new Task[subscribers];

GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
var heapBefore = GC.GetTotalMemory(true);
for (var i = 0; i < subscribers; i++)
{
    var key = "public:feed." + (i % channels);
    var connection = new SseConnection("c" + i, new HashSet<string>(StringComparer.Ordinal) { key }, 256);
    registry.Add(connection);
    var stream = streams[i] = new CountingStream();
    tasks[i] = SseFormatter.WriteAsync(InertiaLiveSseExtensions.StreamAsync(connection, "{}"u8.ToArray(), TimeSpan.FromSeconds(15), null, TimeProvider.System, stop.Token),
        stream, static (item, writer) => writer.Write(item.Data.Span), stop.Token);
}

await WaitCountAsync(subscribers); // all sent "connected" and are parked on the queue
await Task.Delay(200);
GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
var heapIdle = GC.GetTotalMemory(true);
var timers = Timer.ActiveCount;

var evt = new LiveEvent("Updated", LiveChannel.Public("feed.0"));
var receivers = streams.Where((_, i) => i % channels == 0).ToArray();
// warmup
for (var w = 0; w < 5; w++) { var done = Expect(receivers.Length); await live.PublishAsync(evt); await done; }
var baseFlushes = 6;
GC.Collect();
var alloc0 = GC.GetTotalAllocatedBytes(true);
var cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
var publishTicks = 0L;
var wall = Stopwatch.StartNew();
for (var p = 0; p < publishes; p++)
{
    var done = Expect(receivers.Length);
    var t = Stopwatch.GetTimestamp();
    await live.PublishAsync(evt);
    publishTicks += Stopwatch.GetTimestamp() - t;
    await done;
}
wall.Stop();
var cpu = (Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalMicroseconds;
var alloc = GC.GetTotalAllocatedBytes(true) - alloc0;
var delivered = (double)publishes * receivers.Length;
Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture, 
    $"subs={subscribers} channels={channels} receivers/publish={receivers.Length} idleBytes/sub={(heapIdle - heapBefore) / (double)subscribers:F0} timers={timers} " +
    $"alloc/publish={alloc / (double)publishes:F0} alloc/delivered={alloc / delivered:F1} cpu_us/delivered={cpu / delivered:F2} publishCall_us={Stopwatch.GetElapsedTime(0, publishTicks).TotalMicroseconds / publishes:F1} wall_ms/publish={wall.Elapsed.TotalMilliseconds / publishes:F2} bytes/event={streams[0].Bytes / (double)streams[0].Flushes:F0}"));
stop.Cancel();
try { await Task.WhenAll(tasks); } catch (OperationCanceledException) { }

static async Task WaitCountAsync(long n) { while (Volatile.Read(ref CountingStream.Total) < n) await Task.Delay(1); }
static Task Expect(int n) { CountingStream.Done = new(TaskCreationOptions.RunContinuationsAsynchronously); Interlocked.Exchange(ref CountingStream.Remaining, n); return CountingStream.Done.Task; }

sealed class CountingStream : Stream
{
    public long Bytes; public int Flushes;
    public override void Write(ReadOnlySpan<byte> buffer) => Bytes += buffer.Length;
    public override void Write(byte[] buffer, int offset, int count) => Bytes += count;
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) { Bytes += buffer.Length; Flushes++; Interlocked.Increment(ref Total); if (Interlocked.Decrement(ref Remaining) == 0) Done!.TrySetResult(); return default; }
    public static long Total; public static long Remaining = long.MaxValue; public static TaskCompletionSource? Done;
    public override Task FlushAsync(CancellationToken cancellationToken) { Volatile.Write(ref Flushes, Flushes + 1); return Task.CompletedTask; }
    public override void Flush() { }
    public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
    public override long Length => Bytes; public override long Position { get => Bytes; set { } }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) { }
}
