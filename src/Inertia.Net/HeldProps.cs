using System.Buffers;
using System.Buffers.Text;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Caching.Memory;

namespace Inertia.Net;

/// <summary>What the client helper says it holds, and the fingerprints this response answers with (<see cref="InertiaProp.SkipUnchanged"/>).</summary>
internal sealed class HeldProps
{
    private const int MaxHeld = 64; // the header comes from the client; a page has a handful of these props
    private readonly Dictionary<string, string> _held = new(StringComparer.Ordinal);
    private readonly InertiaPageWriter _owner;
    private StringBuilder? _tags;

    public HeldProps(string header, InertiaPageWriter owner)
    {
        _owner = owner;
        foreach (var range in header.AsSpan().Split(','))
        {
            var entry = header.AsSpan()[range].Trim();
            var separator = entry.IndexOf('=');
            if (separator <= 0) continue; // "none"
            if (_held.Count == MaxHeld) break;
            _held[entry[..separator].ToString()] = entry[(separator + 1)..].ToString();
        }
    }

    public SentLists Lists => _owner.SentLists;

    public string? ResponseTags => _tags?.ToString();

    public string? TagOf(string prop) => _held.GetValueOrDefault(prop);

    public void Answer(string prop, string tag, string? changesTo = null)
    {
        _tags = _tags is null ? new StringBuilder() : _tags.Append(',');
        _tags.Append(prop).Append('=').Append(tag);
        if (changesTo is not null) _tags.Append(':').Append(changesTo);
    }

    /// <summary>Whether a prop name can be written in the header as it is.</summary>
    public static bool IsName(string name)
    {
        foreach (var c in name)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or '$')) return false;
        }

        return name.Length > 0;
    }

    /// <summary>96 bits of the value's SHA-256: the value is the identity, whichever page or app instance sent it.</summary>
    public static string Fingerprint(ReadOnlySpan<byte> json)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(json, hash);
        return Base64Url.EncodeToString(hash[..12]);
    }
}

/// <summary>The JSON of lists sent lately, by prop and fingerprint, within a byte budget; least recently used first out.</summary>
internal sealed class SentLists(long maxBytes, TimeProvider time) : IDisposable
{
    private static readonly TimeSpan Kept = TimeSpan.FromMinutes(5);
    private readonly MemoryCache _lists = new(new MemoryCacheOptions { SizeLimit = maxBytes, Clock = new MemoryInertiaCacheStore.CacheClock(time) });

    public byte[]? Get(string prop, string tag) => _lists.TryGetValue((prop, tag), out byte[]? json) ? json : null;

    public void Keep(string prop, string tag, ReadOnlySpan<byte> json)
    {
        if (json.Length > maxBytes / 4 || _lists.TryGetValue((prop, tag), out _)) return; // reading it also renews it
        using var entry = _lists.CreateEntry((prop, tag));
        entry.Size = json.Length;
        entry.SlidingExpiration = Kept;
        entry.Value = json.ToArray();
    }

    /// <summary>
    /// Writes <paramref name="current"/> as changes to <paramref name="old"/>: <c>{"from":[start,count,...],"rows":[...]}</c>. Each pair copies
    /// <c>count</c> rows of the old list from <c>start</c>, or takes the next <c>count</c> of <c>rows</c> when <c>start</c> is -1. False when a value
    /// is not a list, or when the changes are not at least half as small as the list.
    /// </summary>
    public static bool TryWriteChanges(ReadOnlySpan<byte> old, ReadOnlySpan<byte> current, IBufferWriter<byte> output)
    {
        if (Rows(old) is not { } oldRows || Rows(current) is not { } rows) return false;
        List<(int Start, int Count)> runs = [];
        List<Range> sent = [];
        Dictionary<int, int>? byHash = null;
        var expected = 0;
        var bytes = 0;
        foreach (var row in rows)
        {
            var json = current[row];
            var from = expected;
            // Usually the row that was next in the old list; the index of all rows is only built for one that is not.
            if (from >= oldRows.Count || !old[oldRows[from]].SequenceEqual(json))
            {
                if (byHash is null)
                {
                    byHash = new(oldRows.Count);
                    for (var i = 0; i < oldRows.Count; i++) byHash[Hash(old[oldRows[i]])] = i;
                }

                from = byHash.TryGetValue(Hash(json), out var found) && old[oldRows[found]].SequenceEqual(json) ? found : -1;
            }

            if (from < 0)
            {
                expected++; // most likely changed in place
                bytes += json.Length;
                if (bytes > current.Length / 2) return false;
                sent.Add(row);
            }
            else expected = from + 1;

            var runsSoFar = CollectionsMarshal.AsSpan(runs);
            if (runs.Count > 0 && (from < 0 ? runsSoFar[^1].Start < 0 : runsSoFar[^1].Start >= 0 && runsSoFar[^1].Start + runsSoFar[^1].Count == from))
            {
                runsSoFar[^1].Count++;
            }
            else runs.Add((from, 1));
        }

        if (bytes + runs.Count * 8 + 24 > current.Length / 2) return false; // two numbers a run, and the property names
        using var writer = new Utf8JsonWriter(output);
        writer.WriteStartObject();
        writer.WriteStartArray("from");
        foreach (var (start, count) in runs)
        {
            writer.WriteNumberValue(start);
            writer.WriteNumberValue(count);
        }

        writer.WriteEndArray();
        writer.WriteStartArray("rows");
        foreach (var row in sent) writer.WriteRawValue(current[row], skipInputValidation: true);
        writer.WriteEndArray();
        writer.WriteEndObject();
        return true;
    }

    private static int Hash(ReadOnlySpan<byte> row)
    {
        var hash = new HashCode();
        hash.AddBytes(row);
        return hash.ToHashCode();
    }

    private static List<Range>? Rows(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json, new JsonReaderOptions { MaxDepth = int.MaxValue });
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray) return null;
        List<Range> rows = [];
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            var start = (int)reader.TokenStartIndex;
            reader.Skip();
            rows.Add(start..(int)reader.BytesConsumed);
        }

        return rows;
    }

    public void Dispose() => _lists.Dispose();
}

internal sealed partial class PropsWriter
{
    /// <summary>What the client holds; null when it did not say, so every prop is written as usual.</summary>
    public HeldProps? Held { get; set; }

    // A top-level prop that is sent whole: a reload of part of a value is merged by the client.
    private bool CanHold(InertiaProp prop) =>
        Held is not null && _rootKey is { } key && _pathLength == key.Length && HeldProps.IsName(key)
        && (!_isPartial || ((prop.IsAlways || _request.Only is not { } only || Contains(only, Path))
            && !LeadsToAny(_request.Only ?? [], Path) && !LeadsToAny(_request.Except ?? [], Path)));

    // False when the value may hold props of its own, which the walk has to resolve.
    private bool TryWriteHeldValue(string key, InertiaProp prop, object? value, Type declaredType)
    {
        if (value is not (null or JsonElement or JsonNode) && !IsPlain(value, declaredType)) return false;
        using var json = new PooledBufferWriter(1024);
        var page = _writer;
        using (var writer = new Utf8JsonWriter(json, page.Options))
        {
            _writer = writer; // the walk's own writers, so the value has the bytes it has without fingerprints
            try
            {
                if (value is null) writer.WriteNullValue();
                else if (value is JsonElement element) _owner.WriteElement(writer, element);
                else if (value is JsonNode node) _owner.WriteNode(writer, node);
                else WritePlain(value, _owner.TypeEntry(declaredType == typeof(object) ? value.GetType() : declaredType).Info);
            }
            finally { _writer = page; }
        }

        WriteHeld(key, prop, json.WrittenMemory.Span);
        return true;
    }

    private bool IsPlain(object value, Type declaredType)
    {
        if (value is IReadOnlyDictionary<string, object?> or IDictionary<string, object?> or InertiaProp or InertiaPageWriter.LazyDotObject or InertiaPageWriter.PropertyValue) return false;
        var (info, containsProps) = _owner.TypeEntry(declaredType == typeof(object) ? value.GetType() : declaredType);
        return !containsProps
            || (info.Kind == JsonTypeInfoKind.Object && _owner.HoldsNoProps(value, info))
            || (info.Kind == JsonTypeInfoKind.Enumerable && value is System.Collections.IList list && ItemsHoldNoProps(list, info));
    }

    private void WriteHeld(string key, InertiaProp prop, ReadOnlySpan<byte> json)
    {
        var held = Held!;
        var tag = HeldProps.Fingerprint(json);
        var has = _isPartial && !Contains(_request.Reset, Path) ? held.TagOf(key) : null;
        if (string.Equals(has, tag, StringComparison.Ordinal))
        {
            held.Answer(key, tag);
            Skip(prop, "unchanged");
            if (prop.SendsChangedRows) held.Lists.Keep(key, tag, json); // still the base of the next change
            return;
        }

        WriteName(key);
        if (prop.SendsChangedRows)
        {
            held.Lists.Keep(key, tag, json);
            if (has is not null && held.Lists.Get(key, has) is { } old)
            {
                using var changes = new PooledBufferWriter(1024);
                if (SentLists.TryWriteChanges(old, json, changes))
                {
                    _writer.WriteRawValue(changes.WrittenMemory.Span, skipInputValidation: true);
                    held.Answer(key, tag, changesTo: has);
                    return;
                }
            }
        }

        _writer.WriteRawValue(json, skipInputValidation: true);
        held.Answer(key, tag);
    }
}
