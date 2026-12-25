using System.Diagnostics; using System.IO.Compression; using System.Net; using Microsoft.AspNetCore.ResponseCompression; using Inertia.Net; using static Inertia.Net.Inertia;
var mode = args[0]; var url = args[1];
if (mode == "load") { await Load.Run(url, args[2..]); return; }
var b = WebApplication.CreateBuilder(new WebApplicationOptions{ Args = [] , EnvironmentName="Production"}); b.Logging.ClearProviders(); b.WebHost.UseUrls(url);
b.Services.AddInertia(o => { o.Version = "v1"; });
b.Services.AddResponseCompression(o => { o.EnableForHttps = true; });
var app = b.Build();
app.UseResponseCompression(); app.UseInertia();
app.MapGet("/rows/{n:int}", (int n) => Render("Todos/Index", new InertiaProps { ["todos"] = Data.Rows(n), ["filters"] = new { status = "open", sort = "due" }, ["user"] = new { id = 7, name = "Ada Lovelace", email = "ada@example.com" } }));
app.MapGet("/cpu", () => { var p = Process.GetCurrentProcess(); return $"{p.TotalProcessorTime.TotalMilliseconds} {GC.GetTotalAllocatedBytes()} {p.WorkingSet64}"; });
app.Run();
record Row(int Id, string Title, string Assignee, string Status, DateTime Due, int Priority, bool Done, string Notes);
static class Data { static readonly string[] W = "ship review invoice budget draft renew call plan audit migrate sync report customer server index legal travel hiring design metric".Split(' '); static readonly string[] A=["Ada","Grace","Linus","Margaret","Ken","Barbara"];
 public static List<Row> Rows(int n){ var r=new Random(42); var l=new List<Row>(n); for(int i=0;i<n;i++) l.Add(new(i+1000, W[r.Next(20)]+" "+W[r.Next(20)]+" "+r.Next(9999), A[r.Next(6)], r.Next(3)==0?"done":"open", new DateTime(2026,12,1).AddMinutes(r.Next(90000)), r.Next(5), r.Next(2)==0, string.Join(' ',Enumerable.Range(0,8).Select(_=>W[r.Next(20)])))); return l; } }
static class Load { public static async Task Run(string url, string[] a){ using var h=new HttpClient(new SocketsHttpHandler{AutomaticDecompression=DecompressionMethods.None}); 
 foreach (var n in new[]{5,25,200,1000}) foreach (var enc in new[]{"identity","gzip","br","zstd"}) { long bytes=0; string got="";
  async Task<int> Go(double sec){ var sw=Stopwatch.StartNew(); int c=0; await Task.WhenAll(Enumerable.Range(0,8).Select(async _=>{ while(sw.Elapsed.TotalSeconds<sec){ var m=new HttpRequestMessage(HttpMethod.Get,$"{url}/rows/{n}"); m.Headers.Add("X-Inertia","true"); m.Headers.Add("X-Inertia-Version","v1"); m.Headers.TryAddWithoutValidation("Accept-Encoding",enc); using var r=await h.SendAsync(m); var d=await r.Content.ReadAsByteArrayAsync(); r.EnsureSuccessStatusCode(); bytes=d.Length; got=string.Join(",",r.Content.Headers.ContentEncoding); Interlocked.Increment(ref c);} })); return c; }
  await Go(1.0); var s0=(await h.GetStringAsync(url+"/cpu")).Split(' '); var c=await Go(2.0); var s1=(await h.GetStringAsync(url+"/cpu")).Split(' ');
  Console.WriteLine($"rows={n,5} asked={enc,-8} got={got,-5} body={bytes,7} cpu_us/req={(double.Parse(s1[0])-double.Parse(s0[0]))*1000/c,8:F0} alloc/req={(long.Parse(s1[1])-long.Parse(s0[1]))/c,8} req/s={c/2,6} rss={long.Parse(s1[2])/1048576}MB"); } } }
