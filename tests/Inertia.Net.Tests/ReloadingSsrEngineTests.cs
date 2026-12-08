using Microsoft.Extensions.Logging.Abstractions;

namespace Inertia.Net.Tests;

public sealed class ReloadingSsrEngineTests
{
    [Fact]
    public async Task A_new_bundle_does_not_dispose_an_engine_that_is_still_rendering()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var file = Path.GetTempFileName();
        var old = new Renderer("old", wait: true);
        var updated = new Renderer("updated");
        var builds = 0;
        try
        {
            using var engine = ReloadingSsrEngine.Create(file, AppContext.BaseDirectory, reload: true,
                () => Interlocked.Increment(ref builds) == 1 ? old : updated, NullLogger.Instance);
            await engine.StartAsync(cancellation);
            var first = engine.RenderAsync(ReadOnlyMemory<byte>.Empty, cancellation).AsTask();
            await old.Rendering.Task.WaitAsync(cancellation);
            await File.WriteAllTextAsync(file, "updated-bundle", cancellation);

            Assert.Equal("updated", (await engine.RenderAsync(ReadOnlyMemory<byte>.Empty, cancellation)).Message);
            Assert.False(old.Disposed);
            old.Finish.SetResult();
            Assert.Equal("old", (await first).Message);
            Assert.True(old.Disposed);
        }
        finally
        {
            old.Finish.TrySetResult();
            File.Delete(file);
        }
    }

    [Fact]
    public async Task Stopping_the_reload_wrapper_cancels_an_active_render_without_a_request_deadline()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var file = Path.GetTempFileName();
        var renderer = new Renderer("current", wait: true);
        try
        {
            using var engine = ReloadingSsrEngine.Create(file, AppContext.BaseDirectory, reload: true, () => renderer, NullLogger.Instance);
            await engine.StartAsync(cancellation);
            var active = engine.RenderAsync(ReadOnlyMemory<byte>.Empty, CancellationToken.None).AsTask();
            await renderer.Rendering.Task.WaitAsync(cancellation);

            engine.Dispose();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => active.WaitAsync(TimeSpan.FromSeconds(5), cancellation));
            Assert.True(renderer.Disposed);
        }
        finally
        {
            renderer.Finish.TrySetResult();
            File.Delete(file);
        }
    }

    private sealed class Renderer(string version, bool wait = false) : ISsrEngine
    {
        public string Name => "test";
        public bool IsReady => !Disposed;
        public bool Disposed { get; private set; }
        public TaskCompletionSource Rendering { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public async ValueTask<SsrEngineResult> RenderAsync(ReadOnlyMemory<byte> pageJson, CancellationToken cancellationToken)
        {
            Rendering.TrySetResult();
            if (wait) await Finish.Task.WaitAsync(cancellationToken);
            Assert.False(Disposed);
            return SsrEngineResult.Failed(SsrFailure.RenderError, version);
        }

        public void Dispose() => Disposed = true;
    }
}
