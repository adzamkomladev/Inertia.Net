using System.Diagnostics; using System.Security.Cryptography; using System.Text.Json; using System.Collections.Concurrent; using Inertia.Net; using static Inertia.Net.Inertia;
var b = WebApplication.CreateBuilder(new WebApplicationOptions{ EnvironmentName="Production"}); b.Logging.ClearProviders(); b.WebHost.UseUrls(args[0]);
var version="v1"; var keep=false; var requests=0; var loads=0; var tick=0;
b.Services.AddInertia(o => { o.VersionResolver = c => keep && c.Request.Headers.ContainsKey("X-Inertia-Partial-Component") && c.Request.Headers["X-Inertia-Version"].ToString() is {Length:>0} old ? old : version; });
b.Services.AddResponseCompression(o => o.EnableForHttps = true);
var app = b.Build(); app.UseResponseCompression(); app.UseStaticFiles(); app.UseInertia();
var web = new JsonSerializerOptions(JsonSerializerDefaults.Web); var known = new ConcurrentDictionary<string,(int[] ids, ulong[] rows)>();
async Task<object> Stats(int ms, CancellationToken ct){ Interlocked.Increment(ref loads); await Task.Delay(ms, ct); return new { total = 4242 }; }
app.MapGet("/dash", async (HttpContext c, int ms, int? grace) => { Interlocked.Increment(ref requests);
  if (grace is { } g && !c.Request.Headers.ContainsKey("X-Inertia-Partial-Component")) { var t = Stats(ms, default); await Task.WhenAny(t, Task.Delay(g)); return Render("Dash", new InertiaProps{ ["user"]="Ada", ["stats"]= t.IsCompletedSuccessfully ? Prop(() => t.Result) : Defer(() => t) }); }
  return Render("Dash", new InertiaProps{ ["user"]="Ada", ["stats"]=Defer(ct => Stats(ms, ct)) }); });
app.MapGet("/list", (HttpContext c, int n, int change) => { Interlocked.Increment(ref requests);
  var t = Interlocked.Increment(ref tick); var rows = Data.Rows(n); for (var i=0;i<change;i++) rows[(t*37+i*11)%n] = rows[(t*37+i*11)%n] with { Status = "tick "+t };
  var props = new InertiaProps{ ["tick"]=t };
  if (!c.Request.Query.ContainsKey("delta")) { props["todos"]=rows; return Render("List", props); }
  var hashes = rows.Select(r => BitConverter.ToUInt64(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(r, web)))).ToArray(); var ids = rows.Select(r=>r.Id).ToArray();
  var tag = Convert.ToHexString(SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(hashes.AsSpan())))[..16]; known[tag]=(ids,hashes);
  var heldTag = c.Request.Headers["X-Props-Held"].ToString() is { Length:>0 } h ? h.Split('=')[1] : null; c.Response.Headers["X-Props-Tags"]="todos="+tag;
  if (heldTag == tag) return Render("List", props);
  if (heldTag is not null && known.TryGetValue(heldTag, out var old) && old.ids.Length <= ids.Length && old.ids.AsSpan().SequenceEqual(ids.AsSpan(0, old.ids.Length)))
    props["todos"] = Merge(rows.Where((r,i) => i >= old.rows.Length || old.rows[i] != hashes[i]).ToList()).MatchOn("id");
  else props["todos"]=rows; return Render("List", props); });
app.MapGet("/ctl", (string? v, bool? k) => { if (v is not null) version=v; if (k is {} x) keep=x; var p=Process.GetCurrentProcess(); var s=$"{Interlocked.Exchange(ref requests,0)} {Interlocked.Exchange(ref loads,0)}"; return s; });
app.Run();
record Row(int Id, string Title, string Assignee, string Status, DateTime Due, int Priority, bool Done, string Notes);
static class Data { static readonly string[] W = "ship review invoice budget draft renew call plan audit migrate sync report customer server index legal travel hiring design metric".Split(' ');
 public static List<Row> Rows(int n){ var r=new Random(42); var l=new List<Row>(n); for(int i=0;i<n;i++) l.Add(new(i+1000, W[r.Next(20)]+" "+W[r.Next(20)]+" "+r.Next(9999), W[r.Next(20)], r.Next(3)==0?"done":"open", new DateTime(2026,12,1).AddMinutes(r.Next(90000)), r.Next(5), r.Next(2)==0, string.Join(' ',Enumerable.Range(0,8).Select(_=>W[r.Next(20)])))); return l; } }
