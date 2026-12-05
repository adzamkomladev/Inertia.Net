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
        long baseline = 0;
        for (var i = 1; i <= 5000; i++)
        {
            (await engine.RenderAsync(page, TestContext.Current.CancellationToken)).Render!.Dispose();
            if (i == 1000) baseline = Resident();
        }

        var growth = Resident() - baseline;
        TestContext.Current.TestOutputHelper?.WriteLine($"Native RSS growth from render 1,000 to 5,000: {growth / 1024.0 / 1024:F1} MiB; {engine.Recycles} recycles");
        Assert.InRange(growth, long.MinValue, 16L * 1024 * 1024);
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
