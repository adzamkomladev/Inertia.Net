using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Inertia.Net;

internal sealed partial class InertiaPageWriter
{
    // Each writer has fixed serializer settings and integer mode; its HTML and JSON outputs have separate decisions.
    private ConditionalWeakTable<byte[], Decision>? _htmlDecisions, _jsonDecisions;

    private ConditionalWeakTable<byte[], CachedTag>? _tags;
    internal sealed record CachedTag(int Start, int Length, string Value);

    internal string? CachedFingerprint(CachedProp cached)
    {
        if (!(cached.Source == PropSource.Memory && Caching.Store is MemoryInertiaCacheStore { PrivateProps: true }
            || cached.Source == PropSource.Local && Caching.Local is { OwnPropCopies: true })
            || !MemoryMarshal.TryGetArray(cached.Json, out var slice) || slice.Array is not { } bytes) return null;

        var tags = LazyInitializer.EnsureInitialized(ref _tags, static () => new());
        if (tags.TryGetValue(bytes, out var tag))
            return tag.Start == slice.Offset && tag.Length == slice.Count ? tag.Value : null;

        var value = HeldProps.Fingerprint(cached.Json.Span);
        tags.TryAdd(bytes, new CachedTag(slice.Offset, slice.Count, value));
        return value;
    }

    internal sealed record Decision(int Start, int Length, int Depth, bool Identical);

    internal ConditionalWeakTable<byte[], Decision> Decisions(bool html) =>
        LazyInitializer.EnsureInitialized(ref (html ? ref _htmlDecisions : ref _jsonDecisions), static () => new());
}

internal sealed partial class PropsWriter
{
    private PooledBufferWriter? _integerBuffer;

    private void WriteCachedIntegers(CachedProp cached)
    {
        if (_integerBuffer is not { } buffer || _writer.Options.Indented
            || !(cached.Source == PropSource.Memory && _owner.Caching.Store is MemoryInertiaCacheStore { PrivateProps: true }
                || cached.Source == PropSource.Local && _owner.Caching.Local is { OwnPropCopies: true })
            || !MemoryMarshal.TryGetArray(cached.Json, out var slice) || slice.Array is not { } bytes)
        {
            ConvertValue();
            return;
        }

        var table = _owner.Decisions(ReferenceEquals(_writer, _htmlWriter));
        var depth = _writer.CurrentDepth;
        if (table.TryGetValue(bytes, out var decision) && decision.Start == slice.Offset
            && decision.Length == slice.Count && decision.Depth == depth)
        {
            if (decision.Identical) _writer.WriteRawValue(cached.Json.Span, skipInputValidation: true);
            else ConvertValue();
            return;
        }

        // Compare the actual first write, including escaping, against the cached slice. Never serialize it twice.
        var start = checked((int)(_writer.BytesCommitted + _writer.BytesPending));
        ConvertValue();
        _writer.Flush();
        var identical = buffer.WrittenMemory.Span[start..].SequenceEqual(cached.Json.Span);
        table.AddOrUpdate(bytes, new(slice.Offset, slice.Count, depth, identical));

        void ConvertValue()
        {
            using var document = JsonDocument.Parse(cached.Json);
            _owner.WriteElement(_writer, document.RootElement);
        }
    }
}
