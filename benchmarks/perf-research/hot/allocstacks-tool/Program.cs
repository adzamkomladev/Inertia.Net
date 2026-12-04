// Groups AllocationTick events of a .nettrace by type + top N interesting frames. Usage: allocstacks <file.nettrace> [frames]
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.Diagnostics.Tracing.Parsers.Clr;
var path = args[0];
var depth = args.Length > 1 ? int.Parse(args[1]) : 6;
var etlx = TraceLog.CreateFromEventPipeDataFile(path);
using var log = new TraceLog(etlx);
var groups = new Dictionary<string, double>();
double total = 0;
foreach (var ev in log.Events)
{
    if (ev is not GCAllocationTickTraceData tick) continue;
    var stack = ev.CallStack();
    var frames = new List<string>();
    for (var s = stack; s != null && frames.Count < depth; s = s.Caller)
    {
        var name = s.CodeAddress.FullMethodName;
        if (string.IsNullOrEmpty(name)) continue;
        if (name.StartsWith("System.Runtime.CompilerServices") || name.Contains("AsyncMethodBuilder") || name.StartsWith("System.Threading.ExecutionContext") ) continue;
        frames.Add(name.Length > 140 ? name[..140] : name);
    }
    var key = tick.TypeName + "\n      <- " + string.Join("\n      <- ", frames);
    groups[key] = groups.GetValueOrDefault(key) + tick.AllocationAmount64;
    total += tick.AllocationAmount64;
}
foreach (var (k, v) in groups.OrderByDescending(p => p.Value).Take(40))
    Console.WriteLine($"{v * 100 / total,5:F1}%  {k}");
