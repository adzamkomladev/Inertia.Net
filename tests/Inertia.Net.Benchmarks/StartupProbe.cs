using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Inertia.Net.Benchmarks;

/// <summary>
/// Startup and at-rest memory. <c>--startup-probe [runs] [modes]</c> starts this executable as <c>--startup-app MODE</c> (plain | inertia |
/// inertia-dp: <c>AddDataProtection()</c> too) in fresh processes, interleaved, sends 100 requests to <c>/users</c>, waits 2 s and reads
/// VmRSS and the loaded assemblies. Prints the median and range per mode.
/// </summary>
internal static class StartupProbe
{
    public static async Task AppAsync(string mode)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = BenchApp.CreateContentRoot(), EnvironmentName = "Production" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, BenchJsonContext.Default));
        if (mode != "plain") builder.Services.AddInertia(o => o.Share("appName", "Probe"));
        if (mode == "inertia-dp") builder.Services.AddDataProtection();
        var app = builder.Build();
        app.MapGet("/__stats", () => string.Join(",", AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name).Order()));
        if (mode == "plain") app.MapGet("/users", () => Results.Text("<!DOCTYPE html><html><body>" + BenchApp.Component + "</body></html>", "text/html"));
        else
        {
            app.UseInertia();
            app.MapGet("/users", () => Render(BenchApp.Component, BenchApp.Props20()));
        }

        await app.StartAsync();
        Console.WriteLine("PORT " + new Uri(app.Urls.First()).Port.ToString(CultureInfo.InvariantCulture));
        await app.WaitForShutdownAsync();
    }

    public static async Task RunAsync(string[] args)
    {
        var runs = args.Length > 0 ? int.Parse(args[0], CultureInfo.InvariantCulture) : 10;
        var modes = args.Length > 1 ? args[1].Split(',') : ["plain", "inertia", "inertia-dp"];
        var rss = modes.ToDictionary(m => m, _ => new List<double>());
        var assemblies = new Dictionary<string, string>();
        for (var run = 0; run < runs; run++)
        foreach (var mode in modes)
        {
            // Under `dotnet x.dll` the process path is the host: pass the assembly again.
            string[] childArgs = Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet"
                ? [typeof(StartupProbe).Assembly.Location, "--startup-app", mode]
                : ["--startup-app", mode];
            using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, childArgs) { RedirectStandardOutput = true })!;
            try
            {
                var port = int.Parse((await process.StandardOutput.ReadLineAsync())!["PORT ".Length..], CultureInfo.InvariantCulture);
                for (var i = 0; i < 100; i++) await GetAsync(port, "/users");
                await Task.Delay(2000);
                rss[mode].Add(ReadRssKb(process.Id) / 1024.0);
                assemblies[mode] = await GetAsync(port, "/__stats");
            }
            finally
            {
                process.Kill();
                await process.WaitForExitAsync();
            }
        }

        foreach (var mode in modes)
        {
            var values = rss[mode].Order().ToArray();
            var loaded = assemblies[mode][(assemblies[mode].IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..].Split(',');
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{mode}: RSS MB median {values[values.Length / 2]:F1} [{values[0]:F1}-{values[^1]:F1}]; {loaded.Length} assemblies"));
            if (args.Contains("--assemblies")) Console.WriteLine("  " + string.Join(' ', loaded));
        }
    }

    private static double ReadRssKb(int pid) =>
        File.ReadLines($"/proc/{pid}/status").Where(l => l.StartsWith("VmRSS:", StringComparison.Ordinal))
            .Select(l => double.Parse(l.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1], CultureInfo.InvariantCulture)).First();

    private static async Task<string> GetAsync(int port, string path)
    {
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"GET {path} HTTP/1.0\r\nHost: p\r\n\r\n"));
        using var reader = new StreamReader(stream);
        var response = await reader.ReadToEndAsync();
        if (!response.StartsWith("HTTP/1.1 200", StringComparison.Ordinal)) throw new InvalidOperationException(response[..Math.Min(200, response.Length)]);
        return response;
    }
}
