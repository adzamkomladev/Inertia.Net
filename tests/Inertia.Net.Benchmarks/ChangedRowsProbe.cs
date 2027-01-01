using System.Buffers;
using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;

namespace Inertia.Net.Benchmarks;

// Measures the row comparison in isolation with a reusable output buffer. Compression is outside the timed loop.
internal static class ChangedRowsProbe
{
    internal static void Run()
    {
        Console.WriteLine("rows,shape,full_bytes,wire_bytes,gzip_bytes,brotli_bytes,allocated_bytes,median_us,p95_us");
        foreach (var size in new[] { 20, 1000, 5000 })
        {
            var rows = Enumerable.Range(0, size).Select(i => new { id = i, name = $"Example {i}", email = $"user{i}@example.org", active = i % 2 == 0 }).ToArray();
            var old = JsonSerializer.SerializeToUtf8Bytes(rows);
            var edit = rows.ToArray();
            edit[size / 2] = edit[size / 2] with { name = "Edited" };
            var late = rows.ToArray();
            late[^2] = late[^2] with { name = "Changed" };
            late[^1] = late[^1] with { name = "Changed" };
            var extra = rows[0] with { id = size };
            Measure("edit", JsonSerializer.SerializeToUtf8Bytes(edit));
            var split = edit.ToArray();
            split[2] = extra;
            Measure("separated", JsonSerializer.SerializeToUtf8Bytes(split));
            Measure("insert", JsonSerializer.SerializeToUtf8Bytes(rows.Take(size / 2).Append(extra).Concat(rows.Skip(size / 2))));
            Measure("delete", JsonSerializer.SerializeToUtf8Bytes(rows.Where((_, i) => i != size / 2)));
            Measure("append", JsonSerializer.SerializeToUtf8Bytes(rows.Append(extra)));
            Measure("prepend", JsonSerializer.SerializeToUtf8Bytes(rows.Prepend(extra)));
            Measure("late-pair", JsonSerializer.SerializeToUtf8Bytes(late));
            Measure("all", JsonSerializer.SerializeToUtf8Bytes(rows.Select(row => row with { name = "New name" })));

            void Measure(string shape, byte[] current)
            {
                var output = new ArrayBufferWriter<byte>();
                bool Compare()
                {
                    output.ResetWrittenCount();
                    return SentLists.TryWriteChanges(old, current, output);
                }

                var delta = Compare();
                if (shape == "all" ? delta : !delta) throw new InvalidOperationException(shape);
                // A short fixed iteration count can put tiered compilation inside the next measurement.
                var warmup = Stopwatch.StartNew();
                while (warmup.ElapsedMilliseconds < 350) Compare();
                var samples = new double[301];
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < samples.Length; i++)
                {
                    var start = Stopwatch.GetTimestamp();
                    if (Compare() != delta) throw new InvalidOperationException(shape);
                    samples[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                }

                var allocated = (GC.GetAllocatedBytesForCurrentThread() - before) / samples.Length;
                Array.Sort(samples);
                var wire = delta ? output.WrittenSpan : current;
                Console.WriteLine(FormattableString.Invariant($"{size},{shape},{current.Length},{wire.Length},{Compressed(wire, false)},{Compressed(wire, true)},{allocated},{samples[150]:F2},{samples[285]:F2}"));
            }
        }
    }

    private static long Compressed(ReadOnlySpan<byte> bytes, bool brotli)
    {
        using var buffer = new MemoryStream();
        using (Stream stream = brotli ? new BrotliStream(buffer, CompressionLevel.Fastest, leaveOpen: true) : new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
            stream.Write(bytes);
        return buffer.Length;
    }
}
