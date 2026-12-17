using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Inertia.Net;

internal static partial class EmbeddedSsrConsole
{
    // Keep these framing limits in sync with eng/embedded-console.h.
    private const int MaxBytes = 2048;
    private const int MaxMessageBytes = 512;
    private const int MaxMessages = 16;

    public static void Write(ILogger logger, string engine, ReadOnlySpan<byte> pageJson, ReadOnlySpan<byte> records)
    {
        if (records.Length > MaxBytes) return;
        string? component = null;
        for (var i = 0; i < MaxMessages && records.Length >= 3; i++)
        {
            var channel = records[0];
            var length = BinaryPrimitives.ReadUInt16LittleEndian(records[1..]);
            records = records[3..];
            if (length > MaxMessageBytes || length > records.Length) return;
            var level = channel switch
            {
                0 or 1 => LogLevel.Information,
                2 => LogLevel.Warning,
                3 => LogLevel.Error,
                4 => LogLevel.Debug,
                _ => LogLevel.None,
            };
            if (level != LogLevel.None && logger.IsEnabled(level))
            {
                component ??= ReadComponent(pageJson);
                var message = SingleLine(Encoding.UTF8.GetString(records[..length]));
                LogMessage(logger, level, engine, component, message);
            }
            records = records[length..];
        }
    }

    private static string ReadComponent(ReadOnlySpan<byte> pageJson)
    {
        try
        {
            var reader = new Utf8JsonReader(pageJson);
            if (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
            {
                while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                {
                    var isComponent = reader.ValueTextEquals("component"u8);
                    if (!reader.Read()) break;
                    if (isComponent && reader.TokenType == JsonTokenType.String && reader.ValueSpan.Length <= 1024)
                    {
                        var value = reader.GetString()!;
                        return SingleLine(value.Length <= 128 ? value : value[..128]);
                    }
                    reader.Skip();
                }
            }
        }
        catch (JsonException) { }
        return "(unknown)";
    }

    internal static string SingleLine(string text)
    {
        foreach (var c in text)
        {
            if (NeedsReplacement(c))
                return string.Create(text.Length, text, static (destination, source) =>
                {
                    for (var i = 0; i < destination.Length; i++)
                        destination[i] = NeedsReplacement(source[i]) ? ' ' : source[i];
                });
        }
        return text;
    }

    private static bool NeedsReplacement(char c) => char.IsControl(c) || c is '\u2028' or '\u2029';

    [LoggerMessage(Message = "{Engine} SSR console ({Component}) {Message}", SkipEnabledCheck = true)]
    private static partial void LogMessage(ILogger logger, LogLevel level, string engine, string component, string message);
}
