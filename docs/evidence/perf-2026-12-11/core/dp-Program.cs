using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
var services = new ServiceCollection().AddDataProtection().Services.BuildServiceProvider();
var p = services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Inertia.Net.State.v3");
var tl = p.ToTimeLimitedDataProtector();
var state = new byte[85];
var prot = tl.Protect(state, TimeSpan.FromDays(1));
var protPlain = p.Protect(state);
var mode = args[0]; var n = int.Parse(args[1]);
Action run = mode switch {
  "unprotect" => () => tl.Unprotect(prot, out _),
  "protect" => () => tl.Protect(state, TimeSpan.FromDays(1)),
  "unprotect-plain" => () => p.Unprotect(protPlain),
  "protect-plain" => () => p.Protect(state),
  "cdcount-small" => () => _ = Cd(1).Count,
  "cdcount-grown" => () => _ = Cd(4096).Count,
  "cdcount-fixed" => () => _ = Cd(-4096).Count,
  _ => throw new()
};
for (int i = 0; i < n; i++) run();

static System.Collections.Concurrent.ConcurrentDictionary<(string, string, string), long> Cd(int fill)
{
    if (s_cd.TryGetValue(fill, out var d)) return d;
    d = fill < 0 ? new(Environment.ProcessorCount, 31) : new();
    for (var i = 0; i < Math.Abs(fill); i++) d[(i.ToString(), "t", "")] = i;
    return s_cd[fill] = d;
}
partial class Program { static readonly Dictionary<int, System.Collections.Concurrent.ConcurrentDictionary<(string, string, string), long>> s_cd = new(); }
