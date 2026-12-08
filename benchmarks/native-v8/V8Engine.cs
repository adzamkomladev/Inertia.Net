using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Inertia.Net;

// Trusted fixtures only. The runner kills the entire process group on a hang.
internal sealed partial class V8Engine(string bundle, int workers, bool clearScript = false) : ISsrEngine
{
    private readonly BlockingCollection<Job> _jobs = new(workers);
    private readonly List<Thread> _threads = [];
    private sealed record Job(ReadOnlyMemory<byte> Page, TaskCompletionSource<SsrEngineResult> Reply);

    public bool IsReady { get; private set; }
    public string Name => clearScript ? "clearscript" : "native-v8";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
#if !CLEAR_ONLY
        if (!clearScript)
        {
#if !AOT
            NativeLibrary.SetDllImportResolver(typeof(V8Engine).Assembly,
                (name, _, _) => name == "bench_v8" ? NativeLibrary.GetMainProgramHandle() : 0);
#endif
            unsafe { Console.Error.WriteLine($"V8 {Marshal.PtrToStringUTF8(Init())}"); }
        }
#endif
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
#if CLEAR_ONLY || !AOT
        if (clearScript)
        {
            RunClearScript(source, ready);
            return;
        }
#endif
#if !CLEAR_ONLY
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
#endif
    }

#if CLEAR_ONLY || !AOT
    private void RunClearScript(byte[] source, TaskCompletionSource ready)
    {
        try
        {
            using var js = new Microsoft.ClearScript.V8.V8ScriptEngine();
            js.Execute(System.Text.Encoding.UTF8.GetString(source));
            // V8 drains promise callbacks when the outer JS call returns.
            js.Execute("""
                let last;
                function beginRender(json) {
                    last = undefined;
                    renderInertiaPage(json).then(value => { last = value });
                }
                function readRender() { return last }
                """);
            ready.SetResult();
            foreach (var job in _jobs.GetConsumingEnumerable())
            {
                try
                {
                    js.Invoke("beginRender", System.Text.Encoding.UTF8.GetString(job.Page.Span));
                    var json = (string)js.Invoke("readRender");
                    var render = SsrGateway.ParseRender(System.Text.Encoding.UTF8.GetBytes(json));
                    job.Reply.SetResult(render is null ? SsrEngineResult.Failed(SsrFailure.Unknown, "ClearScript render failed")
                        : SsrEngineResult.Rendered(render));
                }
                catch (Exception e) { job.Reply.SetException(e); }
            }
        }
        catch (Exception e) when (ready.TrySetException(e)) { }
    }
#endif

    public void Dispose()
    {
        if (_jobs.IsAddingCompleted) return;
        _jobs.CompleteAdding();
        foreach (var thread in _threads) thread.Join();
        IsReady = false;
    }

#if DIRECT
    private static unsafe delegate* unmanaged<nint> Init;
    private static unsafe delegate* unmanaged<byte*, int, nint> Create;
    private static unsafe delegate* unmanaged<nint, byte*, int, int*, byte*> Call;
    private static unsafe delegate* unmanaged<nint, void> Free;
    internal static unsafe void Bind(nint init, nint create, nint render, nint free)
    {
        Init = (delegate* unmanaged<nint>)init;
        Create = (delegate* unmanaged<byte*, int, nint>)create;
        Call = (delegate* unmanaged<nint, byte*, int, int*, byte*>)render;
        Free = (delegate* unmanaged<nint, void>)free;
    }
    private static unsafe byte* Render(nint worker, byte* page, int length, out int size)
    {
        fixed (int* output = &size) return Call(worker, page, length, output);
    }
#else
    [LibraryImport("bench_v8", EntryPoint = "bench_init")]
    private static partial nint Init();
    [LibraryImport("bench_v8", EntryPoint = "bench_new")]
    private static unsafe partial nint Create(byte* source, int size);
    [LibraryImport("bench_v8", EntryPoint = "bench_render")]
    private static unsafe partial byte* Render(nint worker, byte* page, int size, out int length);
    [LibraryImport("bench_v8", EntryPoint = "bench_free")]
    private static partial void Free(nint worker);
#endif
}
