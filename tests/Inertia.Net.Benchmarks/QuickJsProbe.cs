using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace Inertia.Net.Benchmarks;

/// <summary>
/// The QuickJS sanity gate: process CPU per render (best of 5 rounds) of the 25-row todos page on one worker, for the fixture bundles of
/// tests/Inertia.Net.Ssr.QuickJs.Tests. Fails (exit code 1) above the ceiling of each framework.
/// </summary>
internal static class QuickJsProbe
{
    internal static async Task<int> RunAsync(string fixtures)
    {
        var page = await File.ReadAllBytesAsync(Path.Join(fixtures, "pages", "todos-25.json"));
        var failed = false;
        foreach (var (framework, ceiling) in new[] { ("react", 10.0), ("vue", double.NaN), ("svelte", 1.5) })
        {
            var options = new QuickJsSsrOptions { BundlePath = Path.GetFullPath(Path.Join(fixtures, framework, "embedded.js")), Workers = 1 };
            using var engine = new QuickJsEngine(options, new SsrOptions(), AppContext.BaseDirectory, NullLogger.Instance);
            await engine.StartAsync(CancellationToken.None);
            if (!engine.IsReady) throw new InvalidOperationException($"The {framework} bundle did not start: is the native library built?");
            for (var i = 0; i < 200; i++) (await engine.RenderAsync(page, CancellationToken.None)).Render!.Dispose();

            // Best of 5 rounds: a busy host only adds time.
            const int renders = 200;
            double perRender = double.MaxValue, wall = double.MaxValue;
            using var process = Process.GetCurrentProcess();
            for (var round = 0; round < 5; round++)
            {
                process.Refresh();
                var cpu = process.TotalProcessorTime;
                var started = Stopwatch.GetTimestamp();
                for (var i = 0; i < renders; i++) (await engine.RenderAsync(page, CancellationToken.None)).Render!.Dispose();
                wall = Math.Min(wall, Stopwatch.GetElapsedTime(started).TotalMilliseconds / renders);
                process.Refresh();
                perRender = Math.Min(perRender, (process.TotalProcessorTime - cpu).TotalMilliseconds / renders);
            }

            var verdict = double.IsNaN(ceiling) ? "" : perRender <= ceiling ? $" (ceiling {ceiling} ms: pass)" : $" (ceiling {ceiling} ms: FAIL)";
            failed |= perRender > ceiling;
            Console.WriteLine($"{framework} todos-25: {perRender:F3} ms CPU, {wall:F3} ms wall per render{verdict}");
        }

        return failed ? 1 : 0;
    }
}
