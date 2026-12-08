using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Inertia.Net;

// Trusted fixtures only. The runner kills the entire process group on a hang.
internal sealed partial class V8Engine(string bundle, int workers) : ISsrEngine
{
    private readonly BlockingCollection<Job> _jobs = new(workers);
    private readonly List<Thread> _threads = [];
    private sealed record Job(ReadOnlyMemory<byte> Page, TaskCompletionSource<SsrEngineResult> Reply);

    public bool IsReady { get; private set; }
    public string Name => "native-v8";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        NativeLibrary.SetDllImportResolver(typeof(V8Engine).Assembly,
            (name, _, _) => name == "bench_v8" ? NativeLibrary.GetMainProgramHandle() : 0);
        Console.Error.WriteLine($"V8 {Marshal.PtrToStringUTF8(Init())}");
        var source = await File.ReadAllBytesAsync(bundle, cancellationToken);
        var ready = new List<Task>();
        for (var i = 0; i < workers; ++i)
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ready.Add(started.Task);
            var thread = new Thread(() => Run(source, started)) { IsBackground = true };
            thread.Start();
            _threads.Add(thread);
        }
        await Task.WhenAll(ready);
        IsReady = true;
    }

    public ValueTask<SsrEngineResult> RenderAsync(ReadOnlyMemory<byte> pageJson, CancellationToken cancellationToken)
    {
        var job = new Job(pageJson, new(TaskCreationOptions.RunContinuationsAsynchronously));
        _jobs.Add(job, cancellationToken);
        return new(job.Reply.Task);
    }

    private unsafe void Run(byte[] source, TaskCompletionSource ready)
    {
        nint worker;
        fixed (byte* code = source) worker = Create(code, source.Length);
        if (worker == 0)
        {
            ready.SetException(new InvalidOperationException("V8 bundle failed to load"));
            return;
        }
        try
        {
            ready.SetResult();
            foreach (var job in _jobs.GetConsumingEnumerable())
            {
                try
                {
                    fixed (byte* input = job.Page.Span)
                    {
                        var data = Render(worker, input, job.Page.Length, out var length);
                        var page = data == null ? null : SsrGateway.ParseRender(new ReadOnlySpan<byte>(data, length));
                        job.Reply.SetResult(page is null ? SsrEngineResult.Failed(SsrFailure.Unknown, "V8 render failed")
                            : SsrEngineResult.Rendered(page));
                    }
                }
                catch (Exception e) { job.Reply.SetException(e); }
            }
        }
        finally { Free(worker); }
    }

    public void Dispose()
    {
        if (_jobs.IsAddingCompleted) return;
        _jobs.CompleteAdding();
        foreach (var thread in _threads) thread.Join();
        IsReady = false;
    }

    [LibraryImport("bench_v8", EntryPoint = "bench_init")]
    private static partial nint Init();
    [LibraryImport("bench_v8", EntryPoint = "bench_new")]
    private static unsafe partial nint Create(byte* source, int size);
    [LibraryImport("bench_v8", EntryPoint = "bench_render")]
    private static unsafe partial byte* Render(nint worker, byte* page, int size, out int length);
    [LibraryImport("bench_v8", EntryPoint = "bench_free")]
    private static partial void Free(nint worker);
}
