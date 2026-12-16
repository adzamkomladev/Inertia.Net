using System.Buffers;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Inertia.Net.Tests;

// Prototype for completed compressed replies. The transport never receives the destination buffer.
// Only a write borrows bytes. Anything that can live longer (admission, refresh) must take an owned copy.
internal sealed class DecodedCacheLease : IDisposable
{
    private readonly ArrayPool<byte> _pool;
    private readonly int _length;
    private readonly Lock _gate = new();
    private byte[]? _bytes;
    private int _writers;
    private bool _disposed;

    private DecodedCacheLease(ArrayPool<byte> pool, int length)
    {
        _pool = pool;
        _length = length;
        _bytes = pool.Rent(length);
    }

    internal static DecodedCacheLease? DecodeBrotli(ReadOnlySpan<byte> completedReply, int length, ArrayPool<byte>? pool = null)
    {
        if (length is <= 0 or > PooledBufferWriter.MaxPooledLength) return null;
        var lease = new DecodedCacheLease(pool ?? ArrayPool<byte>.Shared, length);
        try
        {
            if (BrotliDecoder.TryDecompress(completedReply, lease._bytes.AsSpan(0, length), out var written) && written == length)
                return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
        lease.Dispose();
        return null;
    }

    internal byte[] Copy()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _bytes.AsSpan(0, _length).ToArray();
        }
    }

    internal async ValueTask<bool> WritePropAsync(Stream destination, long now, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _writers++;
        }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CacheEntry.TryReadProp(_bytes.AsMemory(0, _length), now, out var prop) || prop.IsStale) return false;
            await destination.WriteAsync(prop.Json, cancellationToken);
            return true;
        }
        finally
        {
            Release(disposing: false);
        }
    }

    public void Dispose() => Release(disposing: true);

    private void Release(bool disposing)
    {
        byte[]? buffer;
        lock (_gate)
        {
            if (disposing) _disposed = true;
            else _writers--;
            if (!_disposed || _writers != 0 || _bytes is null) return;
            buffer = _bytes;
            _bytes = null;
        }
        CryptographicOperations.ZeroMemory(buffer);
        _pool.Return(buffer);
    }
}
