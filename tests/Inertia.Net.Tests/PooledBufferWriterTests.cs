using System.Buffers;
using System.Text;

namespace Inertia.Net.Tests;

public sealed class PooledBufferWriterTests
{
    [Fact]
    public void Growing_past_the_pooled_size_keeps_the_written_bytes()
    {
        using var writer = new PooledBufferWriter();
        var chunk = new byte[64 * 1024];
        for (var i = 0; i < 40; i++)
        {
            chunk.AsSpan().Fill((byte)i);
            writer.Write(chunk);
        }

        Assert.Equal(40 * chunk.Length, writer.WrittenMemory.Length);
        for (var i = 0; i < 40; i++)
        {
            Assert.All(writer.WrittenMemory.Slice(i * chunk.Length, chunk.Length).ToArray(), b => Assert.Equal((byte)i, b));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(512)]
    [InlineData(300000)]
    public void Large_html_escapes_adjacent_and_boundary_matches_with_or_without_room(int spare)
    {
        var text = "<<α" + new string('x', PooledBufferWriter.MaxPooledLength) + "</script>😀<<";
        var expected = Encoding.UTF8.GetBytes(text.Replace("<", "\\u003C", StringComparison.Ordinal));
        using var writer = new PooledBufferWriter(expected.Length + spare);
        writer.Write(Encoding.UTF8.GetBytes(text));
        var original = writer.WrittenMemory[..1];
        writer.EscapeHtmlScriptData();
        Assert.True(writer.WrittenMemory.Span.SequenceEqual(expected));
        Assert.Equal(spare is 0 or 512, original.Equals(writer.WrittenMemory[..1]));
        writer.Reset();
        writer.Write("no matches"u8);
        writer.EscapeHtmlScriptData();
        Assert.True(writer.WrittenMemory.Span.SequenceEqual("no matches"u8));
    }

    [Fact]
    public void Only_arrays_up_to_the_pooled_size_come_from_the_pool()
    {
        Assert.Equal(PooledBufferWriter.MaxPooledLength + 1, PooledBufferWriter.Rent(PooledBufferWriter.MaxPooledLength + 1).Length); // exact, not pooled
        var pooled = PooledBufferWriter.Rent(PooledBufferWriter.MaxPooledLength);
        Assert.Equal(PooledBufferWriter.MaxPooledLength, pooled.Length);
        PooledBufferWriter.Return(pooled);
        PooledBufferWriter.Return(new byte[PooledBufferWriter.MaxPooledLength * 2]); // ignored, no throw
    }
}
