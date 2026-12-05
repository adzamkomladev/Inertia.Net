using System.Diagnostics;

namespace Inertia.Net.Ssr.QuickJs.Tests;

[CollectionDefinition(nameof(QuickJsLeakTests), DisableParallelization = true)]
public sealed class QuickJsLeakCollection;

/// <summary>The leak gate: memory stays flat over thousands of renders on one worker, across runtime recycles.</summary>
[Collection(nameof(QuickJsLeakTests))]
public sealed class QuickJsLeakTests
{
    [Fact]
    public async Task Resident_memory_stays_flat_over_5000_renders()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Resident memory is measured on Linux.");
        using var engine = await QuickJsEngineTests.StartAsync(QuickJsEngineTests.Fixture("react", "embedded.js"));
        var page = QuickJsEngineTests.Page("todos-25");
        // A leak grows in every stretch of renders; the allocator may also grow its heap once (about 17 MiB on Linux, at a varying
        // render), which is not a leak. So the gate is the median growth per 500 renders, after the first 1,000: at most 2 MiB, the
        // 4 KiB per render the gate has always allowed.
        var samples = new List<long>();
        for (var i = 1; i <= 5000; i++)
        {
            (await engine.RenderAsync(page, TestContext.Current.CancellationToken)).Render!.Dispose();
            if (i >= 1000 && i % 500 == 0) samples.Add(Resident());
        }

        var growth = samples.Zip(samples.Skip(1), (before, after) => after - before).Order().ToArray();
        var median = growth[growth.Length / 2];
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Native RSS growth per 500 renders: median {median / 1024.0 / 1024:F2} MiB; total {(samples[^1] - samples[0]) / 1024.0 / 1024:F1} MiB; {engine.Recycles} recycles");
        Assert.InRange(median, long.MinValue, 2L * 1024 * 1024);
        Assert.Equal(5, QuickJsEngineTests.Recycled(engine, 5));
    }

    private static long Resident()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var process = Process.GetCurrentProcess();
        // Native memory only: the GC may keep more of its heap committed on one machine than another, which is not a QuickJS leak.
        return process.WorkingSet64 - GC.GetGCMemoryInfo().TotalCommittedBytes;
    }
}
