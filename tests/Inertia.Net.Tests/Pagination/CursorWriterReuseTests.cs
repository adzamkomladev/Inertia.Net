namespace Inertia.Net.Tests;

public sealed class CursorWriterReuseTests
{
    [Fact]
    public void Many_encodes_on_one_thread_each_round_trip()
    {
        for (var i = 0; i < 2000; i++)
        {
            var direction = i % 2 == 0 ? CursorDirection.After : CursorDirection.Before;
            var text = new Cursor<string>(direction, $"v{i}é");
            Assert.Equal(text, CursorCodec.Decode<string>(CursorCodec.Encode(text)));
            var number = new Cursor<long>(direction, i * 1_000_003L);
            Assert.Equal(number, CursorCodec.Decode<long>(CursorCodec.Encode(number)));
            var tied = CursorCodec.Encode(new Cursor<int>(direction, i), Guid.Empty);
            var decoded = CursorCodec.Decode<int, Guid>(tied)!.Value;
            Assert.Equal(new Cursor<int>(direction, i), decoded.Cursor);
            Assert.Equal(Guid.Empty, decoded.TieBreaker);
        }
    }

    [Fact]
    public void Encoding_still_works_after_an_encode_that_threw_part_way()
    {
        var good = new Cursor<int>(CursorDirection.After, 7);
        var expected = CursorCodec.Encode(good);

        // A value the writer cannot take, after others were written.
        Assert.Throws<NotSupportedException>(() => CursorCodec.Encode(CursorDirection.After, new object[] { 1, "a", new object() }));
        Assert.Equal(expected, CursorCodec.Encode(good));

        // NaN makes the writer itself throw while it holds an open array.
        Assert.ThrowsAny<Exception>(() => CursorCodec.Encode(new Cursor<double>(CursorDirection.After, double.NaN)));
        Assert.Equal(expected, CursorCodec.Encode(good));
        Assert.Equal(good, CursorCodec.Decode<int>(CursorCodec.Encode(good)));

        Assert.Throws<NotSupportedException>(() => CursorCodec.Encode(new Cursor<float>(CursorDirection.After, 1)));
        Assert.Equal(expected, CursorCodec.Encode(good));

        var multi = CursorCodec.Encode(CursorDirection.Before, new object[] { 5, "x" });
        Assert.Equal(CursorDirection.Before, CursorCodec.Decode(multi, [typeof(int), typeof(string)])!.Value.Direction);
        Assert.Equal(new object[] { 5, "x" }, CursorCodec.Decode(multi, [typeof(int), typeof(string)])!.Value.Values);
    }

    [Fact]
    public async Task Threads_do_not_share_a_writer()
    {
        await Task.WhenAll(Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
        {
            for (var i = 0; i < 500; i++)
            {
                var cursor = new Cursor<long>(CursorDirection.After, worker * 1_000_000L + i);
                Assert.Equal(cursor, CursorCodec.Decode<long>(CursorCodec.Encode(cursor)));
            }
        }, TestContext.Current.CancellationToken)));
    }
}
