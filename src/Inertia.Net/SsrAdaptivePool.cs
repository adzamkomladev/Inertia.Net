using System.Collections.Concurrent;
using System.Diagnostics;

namespace Inertia.Net;

/// <summary>Experimental embedded SSR sizing. Set <see cref="SsrOptions.ExperimentalAdaptivePool"/> to opt in instead of using a fixed worker count.</summary>
public sealed class SsrAdaptivePoolOptions
{
    /// <summary>Workers started and kept ready. Default 1.</summary>
    public int MinWorkers { get; set; } = 1;
    /// <summary>Maximum worker count (1–64), also capped by a positive MaxActive. Default 4.</summary>
    public int MaxWorkers { get; set; } = 4;
    /// <summary>Time an extra worker must be idle before retirement. Default one minute.</summary>
    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromMinutes(1);
    /// <summary>Minimum interval between capacity changes. Default five seconds.</summary>
    public TimeSpan Cooldown { get; set; } = TimeSpan.FromSeconds(5);
}

internal sealed class SsrAdaptivePool<T> : IDisposable where T : class
{
    private readonly SsrOptions _ssr;
    private readonly SsrAdaptivePoolOptions _options;
    private readonly string _engine;
    private readonly Func<CancellationToken, T> _create;
    private readonly Func<T, Task> _started;
    private readonly Func<bool> _queued;
    private readonly TimeSpan _startup;
    private readonly Lock _gate = new();
    private readonly HashSet<T> _extra = [];
    private readonly CancellationTokenSource _stop = new();
    private readonly ITimer _timer;
    private readonly TimeProvider _clock;
    private readonly Func<TimeSpan, TimeSpan, bool>? _headroom;
    private readonly long _generation;
    private long _changed;
    private long _sample;
    private TimeSpan _cpu;
    private bool _growing;
    private bool _disposed;

    internal SsrAdaptivePool(SsrOptions ssr, string engine, TimeSpan startup, Func<CancellationToken, T> create,
        Func<T, Task> started, Func<bool> queued, TimeProvider? clock = null, Func<TimeSpan, TimeSpan, bool>? headroom = null)
    {
        _ssr = ssr;
        _options = ssr.ExperimentalAdaptivePool!;
        _engine = engine;
        _create = create;
        _started = started;
        _queued = queued;
        _startup = startup;
        _clock = clock ?? TimeProvider.System;
        _headroom = headroom;
        // A reloaded bundle starts with its own minimum. Draining workers from the old bundle no longer resize the gateway.
        _generation = Interlocked.Increment(ref ssr.WorkerGeneration);
        ssr.WorkerLimiter?.Resize(_options.MinWorkers);
        // Only opted-in pools sample pressure. Require two consecutive observations before adding a worker.
        using (ExecutionContext.SuppressFlow())
            _timer = _clock.CreateTimer(static state => ((SsrAdaptivePool<T>)state!).Sample(), this,
                TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(100));
    }

    internal T[] Snapshot()
    {
        lock (_gate) return [.. _extra];
    }

    private void Sample()
    {
        lock (_gate)
        {
            if (_disposed || _growing || _generation != Volatile.Read(ref _ssr.WorkerGeneration)) return;
            var limit = Math.Min(_options.MaxWorkers, _ssr.Concurrency.MaxActive is > 0 and var active ? active : 64);
            if (_extra.Count + _options.MinWorkers >= limit || !(_ssr.WorkerLimiter?.Queued ?? _queued()))
            {
                _sample = 0;
                return;
            }
            var now = _clock.GetTimestamp();
            try
            {
                // No Process object per sample; memory is only read once the CPU leaves room.
                var cpu = Environment.CpuUsage.TotalTime;
                var previous = _sample;
                var used = cpu - _cpu;
                (_sample, _cpu) = (now, cpu);
                if (previous == 0 || !Cooled(now)) return;
                var elapsed = _clock.GetElapsedTime(previous, now);
                if (!(_headroom?.Invoke(used, elapsed) ?? (HasCpuHeadroom(used, elapsed, Environment.ProcessorCount) && HasMemoryHeadroom())))
                {
                    SsrWorkerMetrics.Event(_ssr, _engine, "constrained");
                    return;
                }
            }
            catch (Exception error) when (error is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception or IOException)
            {
                _sample = 0;
                SsrWorkerMetrics.Event(_ssr, _engine, "sample-failed");
                return;
            }
            _changed = now;
            _sample = 0;
            _growing = true;
            _ = GrowAsync();
        }
    }

    internal static bool HasHeadroom(TimeSpan cpu, TimeSpan elapsed, int processors, long load, long high, long rss, long available) =>
        HasCpuHeadroom(cpu, elapsed, processors) && HasMemoryHeadroom(load, high, rss, available);

    private static bool HasCpuHeadroom(TimeSpan cpu, TimeSpan elapsed, int processors) => cpu.TotalSeconds < elapsed.TotalSeconds * processors * 0.85;

    private static bool HasMemoryHeadroom(long load, long high, long rss, long available) => load < high * 0.9 && rss < available * 0.8;

    private static bool HasMemoryHeadroom()
    {
        var memory = GC.GetGCMemoryInfo();
        return HasMemoryHeadroom(memory.MemoryLoadBytes, memory.HighMemoryLoadThresholdBytes, Environment.WorkingSet, memory.TotalAvailableMemoryBytes);
    }

    private bool Cooled(long now) => _changed == 0 || _clock.GetElapsedTime(_changed, now) >= _options.Cooldown;

    private async Task GrowAsync()
    {
        T? worker = null;
        try
        {
            using var startup = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            startup.CancelAfter(_startup);
            worker = _create(startup.Token);
            _extra.Add(worker); // called under the gate, before the first await
            await _started(worker).ConfigureAwait(false);
            lock (_gate)
            {
                if (!_disposed && _generation == Volatile.Read(ref _ssr.WorkerGeneration))
                    _ssr.WorkerLimiter?.Resize(_options.MinWorkers + _extra.Count);
            }
            SsrWorkerMetrics.Event(_ssr, _engine, "grow");
        }
        catch (Exception)
        {
            lock (_gate) if (worker is not null) _extra.Remove(worker);
            SsrWorkerMetrics.Event(_ssr, _engine, "growth-failed");
        }
        finally
        {
            lock (_gate) _growing = false;
        }
    }

    // Called only by an extra worker. The minimum never polls, and an active render cannot be retired.
    internal IEnumerable<TJob> Consume<TJob>(T worker, BlockingCollection<TJob> jobs)
    {
        var idle = _clock.GetTimestamp();
        while (!jobs.IsCompleted)
        {
            if (jobs.TryTake(out var job, 100))
            {
                yield return job;
                idle = _clock.GetTimestamp();
                continue;
            }
            if (jobs.Count == 0 && TryRetire(worker, idle)) yield break;
        }
    }

    internal bool TryRetire(T worker, long idleSince)
    {
        lock (_gate)
        {
            var now = _clock.GetTimestamp();
            if (_disposed || _growing || _generation != Volatile.Read(ref _ssr.WorkerGeneration)
                || !Cooled(now) || _clock.GetElapsedTime(idleSince, now) < _options.IdleTimeout
                || _ssr.WorkerLimiter?.Queued == true || !_extra.Remove(worker)) return false;
            _changed = now;
            _ssr.WorkerLimiter?.Resize(_options.MinWorkers + _extra.Count);
            SsrWorkerMetrics.Event(_ssr, _engine, "retire");
            return true;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _timer.Dispose();
        }
        _stop.Cancel();
        _stop.Dispose();
    }
}
