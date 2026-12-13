using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Inertia.Net;
using Inertia.Net.Live.Sse;

var payload = JsonElement.Parse("""{"__inertia":{"event":"E"}}""");
var message = new LiveMessage(new LiveEvent("E", LiveChannel.Public("feed")), payload);
var other = new LiveMessage(new LiveEvent("E", LiveChannel.Public("other")), payload);
Console.WriteLine($"{Environment.Version} {args[0]}");
foreach (var count in new[] { 32, 2800 })
{
    var hub = new SseLiveConnections();
    var stream = new SseConnection("s", ["public:feed"], 4);
    hub.Add(stream);
    hub.Remove(stream);
    var epoch = stream.Position!.Split('.')[0];
    for (int i = 1; i <= count; i++) hub.DeliverAsync(i % 3 == 0 ? other : message).GetAwaiter().GetResult();
    foreach (int gap in new[] { 0, 1, 8, count })
    {
        string cursor = $"{epoch}.{count - gap}";
        var expected = Enumerable.Range(count - gap + 1, gap).Where(i => i % 3 != 0).ToArray();
        void Rejoin()
        {
            if (!hub.Add(stream, cursor) || stream.Replay.Length != expected.Length || stream.Position != cursor)
                throw new Exception("wrong resume");
            hub.Remove(stream);
        }
        Rejoin();
        for (int i = 0; i < expected.Length; i++)
            if (!Encoding.UTF8.GetString(stream.Replay[i]).EndsWith($"id: {epoch}.{expected[i]}\n\n", StringComparison.Ordinal))
                throw new Exception("wrong event order");
        var iterations = gap > 100 ? 400 : 4000;
        if (args.Contains("--steady"))
        {
            for (int i = 0; i < (gap > 100 ? 3000 : 10000); i++) Rejoin();
            Thread.Sleep(100);
            iterations *= 2;
        }
        Measure($"history={count} gap={gap} frames={expected.Length}", iterations, Rejoin);
    }
}
var publisher = new SseLiveConnections();
Measure("publish (no listeners)", 50000, () => publisher.DeliverAsync(message).GetAwaiter().GetResult());

static void Measure(string label, int n, Action run)
{
    for (int i = 0; i < n / 2; i++) run();
    for (int round = 1; round <= 3; round++)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        for (int i = 0; i < n; i++) run();
        var ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds / n;
        var bytes = (GC.GetAllocatedBytesForCurrentThread() - before) / n;
        Console.WriteLine($"{label} run={round} {ns:F0} ns/op {bytes} B/op");
    }
}
