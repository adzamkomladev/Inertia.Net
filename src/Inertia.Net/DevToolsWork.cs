using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Inertia.Net;

internal sealed partial class DevToolsCapture
{
    internal const int MaxPaths = 512, MaxPathLength = 256;
    internal DevToolsRecorder? Recorder { get; init; }
    internal bool Partial { get; set; }
    internal string? RenderOutcome { get; set; }
    private readonly Dictionary<string, Work> _work = new(StringComparer.Ordinal);
    internal int PathLimit { get; init; } = MaxPaths;
    internal void Truncate() => _truncated = true;
    private bool _truncated;

    private sealed class Work(string path)
    {
        internal readonly string Path = path;
        internal readonly long Started = Stopwatch.GetTimestamp();
        internal bool Lazy;
        internal int Loaders;
        internal string? Skip;
        internal string Layer = "none";
        internal string Outcome = "bypass";
        internal long? Bytes;
        internal double Duration;
    }

    private Work? Find(ReadOnlySpan<char> path) =>
        _work.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(path, out var work) ? work : null;

    private Work? Track(ReadOnlySpan<char> path, InertiaProp? prop)
    {
        if (Find(path) is not { } work)
        {
            if (_work.Count >= PathLimit || path.Length > MaxPathLength)
            {
                _truncated = true;
                return null;
            }
            work = new Work(new string(path));
            _work.Add(work.Path, work);
        }
        work.Lazy |= prop?.HasLoader == true;
        return work;
    }

    internal void Skip(ReadOnlySpan<char> path, InertiaProp? prop, string reason)
    {
        if (Track(path, prop) is { } work) work.Skip = reason;
    }

    internal void Loaded(ReadOnlySpan<char> path)
    {
        if (Find(path) is not { } work) return;
        work.Lazy = true;
        work.Loaders++;
    }

    internal object? Shared(string key, Func<Microsoft.AspNetCore.Http.HttpContext, object?> factory,
        Microsoft.AspNetCore.Http.HttpContext context, bool skip)
    {
        var work = Track(key, null);
        if (work is null) return skip ? null : factory(context);
        work.Lazy = true;
        if (skip) return null;
        work.Loaders++;
        var start = Stopwatch.GetTimestamp();
        try { return factory(context); }
        finally { work.Duration += Stopwatch.GetElapsedTime(start).TotalMilliseconds; }
    }

    internal void Cache(ReadOnlySpan<char> path, PropSource source, bool stale)
    {
        if (Find(path) is not { } work) return;
        work.Layer = LayerName(source);
        work.Outcome = source == PropSource.Loader ? "miss" : stale ? "stale" : "fresh";
        if (source == PropSource.Loader && work.Lazy) Loaded(path);
        if (work.Duration <= 0) RecordDuration(path, Stopwatch.GetElapsedTime(work.Started));
    }

    internal static string LayerName(PropSource source) => source switch
    {
        PropSource.Loader => "loader",
        PropSource.Local => "local",
        PropSource.Memory => "memory",
        PropSource.Joined => "joined",
        _ => "store",
    };

    // Measure the final buffer, including compact HTML escapes and raw converters. No getter, reserialization or body copy.
    internal void Measure(ReadOnlySpan<byte> page)
    {
        if (_work.Count == 0) return;
        try
        {
            var reader = new Utf8JsonReader(page);
            while (reader.Read())
            {
                if (reader.CurrentDepth != 1 || reader.TokenType != JsonTokenType.PropertyName || !reader.ValueTextEquals("props"u8)) continue;
                reader.Read();
                MeasureValue(ref reader, "");
                break;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Writer depth settings or a raw value may exceed the inspector's limits.
            _truncated = true;
        }
    }

    private bool MeasureValue(ref Utf8JsonReader reader, string? path)
    {
        var start = reader.TokenStartIndex;
        var sensitive = false;
        if (reader.TokenType is JsonTokenType.StartArray or JsonTokenType.StartObject)
        {
            var index = 0;
            while (reader.Read() && reader.TokenType is not (JsonTokenType.EndObject or JsonTokenType.EndArray))
            {
                string? name = null;
                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    if (reader.ValueSpan.Length <= MaxPathLength * 6) name = reader.GetString();
                    reader.Read();
                    if (name is null || Recorder?.IsSensitive(name) == true)
                    {
                        sensitive = true;
                        reader.Skip();
                        continue;
                    }
                }
                else if (path is not null && index < PathLimit) name = index++.ToString(CultureInfo.InvariantCulture);

                string? child = null;
                if (path is not null && name is not null && path.Length + name.Length <= MaxPathLength)
                {
                    var candidate = path.Length == 0 ? name : path + "." + name;
                    if (_work.ContainsKey(candidate)) child = candidate;
                }

                // An untracked top-level value: nothing below it is tracked, and no tracked parent needs to know whether it is redacted.
                if (child is null && path is { Length: 0 })
                {
                    reader.Skip();
                    continue;
                }
                sensitive |= MeasureValue(ref reader, child);
            }
        }
        if (!sensitive && path is { Length: > 0 } && Find(path) is { } work)
            work.Bytes = reader.BytesConsumed - start;
        return sensitive;
    }

    internal void WriteWork(Utf8JsonWriter writer)
    {
        if (RenderOutcome is not null) writer.WriteString("ssrOutcome", RenderOutcome);
        if (_truncated) writer.WriteBoolean("propWorkTruncated", true);
        writer.WriteStartObject("propWork");
        foreach (var work in _work.Values)
        {
            if (work.Path.Split('.').Any(name => Recorder?.IsSensitive(name) == true)) continue;
            writer.WriteStartObject(work.Path);
            writer.WriteBoolean("included", work.Skip is null);
            writer.WriteString("reason", work.Skip ?? "included");
            writer.WriteString("input", work.Lazy ? "loader" : "eager");
            writer.WriteNumber("loaders", work.Loaders);
            writer.WriteString("layer", work.Layer);
            writer.WriteString("outcome", work.Outcome);
            writer.WriteNumber("durationMs", Math.Round(work.Duration, 2));
            if (work.Bytes is { } bytes) writer.WriteNumber("bytes", bytes);
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
    }
}

internal sealed partial class DevToolsRecorder
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "Inertia {Visit} page JSON is {Bytes} bytes, exceeding the {Budget} byte budget.")]
    private static partial void LogBudget(ILogger logger, string visit, int bytes, int budget);
}
