using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.ObjectPool;
using Microsoft.Extensions.Options;

namespace Inertia.Net;

/// <summary>
/// Carries flash data, validation errors and history flags from a redirecting request to the next one.
/// The middleware loads the state at the start of a request and then either saves new state (the response is a redirect)
/// or clears it (consumed). Implementations only move opaque bytes.
/// </summary>
public interface IInertiaStateStore
{
    /// <summary>Returns the stored state, null when there is none, or an empty array when unreadable state must be cleared.</summary>
    ValueTask<byte[]?> LoadAsync(HttpContext httpContext);

    /// <summary>Stores <paramref name="state"/> for the next request. Called before the response headers are sent.</summary>
    ValueTask SaveAsync(HttpContext httpContext, byte[] state);

    /// <summary>Removes the stored state. Called before the response headers are sent.</summary>
    ValueTask ClearAsync(HttpContext httpContext);
}

/// <summary>
/// Default store: a Data Protection encrypted, HttpOnly, SameSite=Lax cookie. Needs no session and is Native AOT safe.
/// Tampered or undecryptable cookies are ignored and deleted.
/// </summary>
internal sealed partial class CookieInertiaStateStore : IInertiaStateStore
{
    internal const int SizeWarningThreshold = 4000;

    // Flash and errors live for one redirect; a captured cookie must not stay valid for ever.
    internal static readonly TimeSpan Lifetime = TimeSpan.FromDays(1);

    private readonly Func<IDataProtectionProvider> _dataProtection;
    private readonly string? _mount;
    private ITimeLimitedDataProtector? _protector;
    private readonly string _cookieName;
    private readonly CookieSecurePolicy _securePolicy;
    private readonly ILogger _logger;
    private readonly bool _remember;

    // Unprotecting costs about 84k instructions (Data Protection derives keys for every payload), and the request after a redirect
    // usually reaches the process that wrote the cookie. So, with State.RememberWrittenCookies, each cookie this store writes is remembered with its state, used once,
    // for at most a minute; any other value, or a replayed one, is unprotected as before. Bounded: cleared when full.
    internal const int MemoLimit = 1024;
    internal const long MemoMilliseconds = 60_000;
    // Fixed lock count, and a counter of its own: ConcurrentDictionary.Count takes every lock, and its lock array grows with the
    // table (measured: about 110k instructions per write once 1024 entries had been held).
    private readonly ConcurrentDictionary<string, (byte[] State, long Until)> _written = new(Environment.ProcessorCount, 31, StringComparer.Ordinal);
    private int _writtenCount;

    public CookieInertiaStateStore(IDataProtectionProvider dataProtection, IOptions<InertiaOptions> options, ILogger<CookieInertiaStateStore> logger)
        : this(() => dataProtection, options, logger)
    {
    }

    // Data Protection is resolved on the first state cookie, not at startup: a GET without the cookie never builds its services.
    [ActivatorUtilitiesConstructor]
    public CookieInertiaStateStore(IServiceProvider services, IOptions<InertiaOptions> options, ILogger<CookieInertiaStateStore> logger)
        : this(services.GetRequiredService<IDataProtectionProvider>, options, logger)
    {
    }

    private CookieInertiaStateStore(Func<IDataProtectionProvider> dataProtection, IOptions<InertiaOptions> options, ILogger<CookieInertiaStateStore> logger)
    {
        _dataProtection = dataProtection;
        _mount = options.Value.Mount;
        _cookieName = options.Value.State.CookieName;
        _securePolicy = options.Value.State.CookieSecurePolicy;
        _remember = options.Value.State.RememberWrittenCookies;
        _logger = logger;
    }

    // A race creates two equal protectors; either is fine.
    private ITimeLimitedDataProtector Protector => _protector ??= CreateProtector();

    private ITimeLimitedDataProtector CreateProtector()
    {
        var protector = _dataProtection().CreateProtector("Inertia.Net.State.v3");
        return (_mount is { } mount ? protector.CreateProtector(mount) : protector).ToTimeLimitedDataProtector();
    }

    public ValueTask<byte[]?> LoadAsync(HttpContext httpContext)
    {
        if (!InertiaCookies.MayHave(httpContext.Request, _cookieName)
            || !httpContext.Request.Cookies.TryGetValue(_cookieName, out var value) || string.IsNullOrEmpty(value))
        {
            return ValueTask.FromResult<byte[]?>(null);
        }

        if (_remember && _written.TryRemove(value, out var written))
        {
            Interlocked.Decrement(ref _writtenCount);
            if (Environment.TickCount64 < written.Until) return ValueTask.FromResult<byte[]?>(written.State);
        }

        try
        {
            return ValueTask.FromResult<byte[]?>(Protector.Unprotect(WebEncoders.Base64UrlDecode(value)));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            LogUnreadable(_logger, _cookieName, ex);
            return ValueTask.FromResult<byte[]?>([]);
        }
    }

    public ValueTask SaveAsync(HttpContext httpContext, byte[] state)
    {
        var value = WebEncoders.Base64UrlEncode(Protector.Protect(state, Lifetime));
        // The first errors reach the form; a cookie the browser drops would lose them all, and the flash. Not split over several
        // cookies: default proxy header buffers (4 KB for a response in nginx) would then fail the request instead.
        if (value.Length > SizeWarningThreshold
            && InertiaStateSerializer.KeepFirstErrors(state, state.Length - ((value.Length - SizeWarningThreshold) * 3 / 4) - 32) is { } kept)
        {
            LogErrorsDropped(_logger, _cookieName, value.Length);
            state = kept;
            value = WebEncoders.Base64UrlEncode(Protector.Protect(state, Lifetime));
        }

        if (value.Length > SizeWarningThreshold)
        {
            LogTooLarge(_logger, _cookieName, value.Length);
        }
        else if (_remember)
        {
            if (Interlocked.Increment(ref _writtenCount) > MemoLimit)
            {
                _written.Clear(); // approximate under races: it only bounds the memory
                Volatile.Write(ref _writtenCount, 1);
            }

            _written[value] = (state, Environment.TickCount64 + MemoMilliseconds);
        }

        httpContext.Response.Cookies.Append(_cookieName, value, CreateCookieOptions(httpContext));
        return ValueTask.CompletedTask;
    }

    public ValueTask ClearAsync(HttpContext httpContext)
    {
        httpContext.Response.Cookies.Delete(_cookieName, CreateCookieOptions(httpContext));
        return ValueTask.CompletedTask;
    }

    private CookieOptions CreateCookieOptions(HttpContext httpContext) => new()
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Lax,
        Secure = InertiaCookies.IsSecure(_securePolicy, httpContext.Request),
        Path = "/",
        IsEssential = true,
    };

    [LoggerMessage(1, LogLevel.Debug, "Ignoring the unreadable Inertia state cookie '{CookieName}'.")]
    private static partial void LogUnreadable(ILogger logger, string cookieName, Exception exception);

    [LoggerMessage(2, LogLevel.Warning, "The Inertia state cookie '{CookieName}' is {Length} bytes; browsers drop cookies over 4096 bytes. Flash less data or use the session store (options.State.UseSession()).")]
    private static partial void LogTooLarge(ILogger logger, string cookieName, int length);

    [LoggerMessage(3, LogLevel.Warning, "The Inertia state cookie '{CookieName}' would be {Length} bytes; browsers drop cookies over 4096 bytes, so only the first validation errors were kept. Use the session store (options.State.UseSession()) to keep them all.")]
    private static partial void LogErrorsDropped(ILogger logger, string cookieName, int length);
}

/// <summary>Opt-in store backed by <see cref="ISession"/>. Needs <c>AddSession()</c> and <c>app.UseSession()</c> before <c>app.UseInertia()</c>.</summary>
internal sealed class SessionInertiaStateStore(IOptions<InertiaOptions> options, IOptions<SessionOptions> sessionOptions) : IInertiaStateStore
{
    private readonly string _key = options.Value.State.CookieName;
    private readonly string? _sessionCookie = sessionOptions.Value.Cookie.Name;

    public async ValueTask<byte[]?> LoadAsync(HttpContext httpContext)
    {
        var session = GetSession(httpContext);

        // Without the session cookie the session is new and holds no state: skip the store round trip (a distributed cache read),
        // which UseInertia() would otherwise pay on every request, including API calls and first visits.
        if (_sessionCookie is not null && (!InertiaCookies.MayHave(httpContext.Request, _sessionCookie) || !httpContext.Request.Cookies.ContainsKey(_sessionCookie)))
        {
            return null;
        }

        await session.LoadAsync(httpContext.RequestAborted);
        return session.TryGetValue(_key, out var state) ? state : null;
    }

    public ValueTask SaveAsync(HttpContext httpContext, byte[] state)
    {
        GetSession(httpContext).Set(_key, state);
        return ValueTask.CompletedTask;
    }

    public ValueTask ClearAsync(HttpContext httpContext)
    {
        GetSession(httpContext).Remove(_key);
        return ValueTask.CompletedTask;
    }

    private static ISession GetSession(HttpContext httpContext) =>
        httpContext.Features.Get<ISessionFeature>()?.Session
        ?? throw new InvalidOperationException("The Inertia session state store needs services.AddSession() and app.UseSession() before app.UseInertia().");
}

/// <summary>
/// The persisted state: <c>{"errors":{bag:{field:[messages]}},"flash":{key:value},"clearHistory":true,"preserveFragment":true}</c>.
/// Written and read with <see cref="Utf8JsonWriter"/>/<see cref="JsonDocument"/> (no reflection); flash values are serialized with
/// the page serializer options at persist time and restored as <see cref="JsonElement"/>s, which the page writer emits verbatim.
/// </summary>
internal static class InertiaStateSerializer
{
    // Keep plaintext state in a private pool. Growth discards the old array, and only cleared buffers are reused.
    private static readonly DefaultObjectPool<ArrayBufferWriter<byte>> Buffers = new(new StateBufferPolicy());

    private sealed class StateBufferPolicy : PooledObjectPolicy<ArrayBufferWriter<byte>>
    {
        public override ArrayBufferWriter<byte> Create() => new(256);

        public override bool Return(ArrayBufferWriter<byte> buffer)
        {
            buffer.Clear();
            return buffer.Capacity <= 16 * 1024;
        }
    }

    public static byte[] Serialize(InertiaFeature feature, JsonSerializerOptions serializerOptions)
    {
        var buffer = Buffers.Get();
        try
        {
            WriteState(buffer, feature, serializerOptions);
            return buffer.WrittenSpan.ToArray();
        }
        finally
        {
            Buffers.Return(buffer);
        }
    }

    private static void WriteState(ArrayBufferWriter<byte> buffer, InertiaFeature feature, JsonSerializerOptions serializerOptions)
    {
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            if (feature.Errors is { Count: > 0 } bags)
            {
                writer.WriteStartObject("errors");
                foreach (var (bag, errors) in bags)
                {
                    writer.WriteStartObject(bag);
                    foreach (var (field, messages) in errors)
                    {
                        writer.WriteStartArray(field);
                        foreach (var message in messages)
                        {
                            writer.WriteStringValue(message);
                        }

                        writer.WriteEndArray();
                    }

                    writer.WriteEndObject();
                }

                writer.WriteEndObject();
            }

            if (feature.FlashData is { Count: > 0 } flash)
            {
                writer.WriteStartObject("flash");
                foreach (var (key, value) in flash)
                {
                    writer.WritePropertyName(key);
                    switch (value)
                    {
                        case null:
                            writer.WriteNullValue();
                            break;
                        case JsonElement element:
#pragma warning disable CA2263 // GetTypeInfo<T>() exists only on .NET 11; net10.0 compiles this line too.
                            JsonSerializer.Serialize(writer, element, serializerOptions.GetTypeInfo(typeof(JsonElement)));
#pragma warning restore CA2263
                            break;
                        default:
                            JsonSerializer.Serialize(writer, value, serializerOptions.GetTypeInfo(value.GetType()));
                            break;
                    }
                }

                writer.WriteEndObject();
            }

            if (feature.HistoryCleared)
            {
                writer.WriteBoolean("clearHistory", true);
            }

            if (feature.FragmentPreserved)
            {
                writer.WriteBoolean("preserveFragment", true);
            }

            writer.WriteEndObject();
        }
    }

    /// <summary>
    /// <paramref name="state"/> with only the first error fields, so that it fits <paramref name="maxBytes"/>; null when it has no errors
    /// to drop or does not fit even with one field.
    /// </summary>
    public static byte[]? KeepFirstErrors(byte[] state, int maxBytes)
    {
        using var document = JsonDocument.Parse(state);
        if (!document.RootElement.TryGetProperty("errors"u8, out var bags)) return null;
        var budget = maxBytes - (state.Length - JsonMarshal.GetRawUtf8Value(bags).Length);
        var buffer = new ArrayBufferWriter<byte>(state.Length);
        var kept = false;
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var member in document.RootElement.EnumerateObject())
            {
                if (!member.NameEquals("errors"u8))
                {
                    member.WriteTo(writer);
                    continue;
                }

                writer.WriteStartObject("errors"u8);
                foreach (var bag in member.Value.EnumerateObject())
                {
                    budget -= bag.Name.Length + 8;
                    if (budget < 0) break;
                    writer.WriteStartObject(bag.Name);
                    foreach (var field in bag.Value.EnumerateObject())
                    {
                        budget -= JsonMarshal.GetRawUtf8PropertyName(field).Length + JsonMarshal.GetRawUtf8Value(field.Value).Length + 4;
                        if (budget < 0) break;
                        field.WriteTo(writer);
                        kept = true;
                    }

                    writer.WriteEndObject();
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return kept ? buffer.WrittenSpan.ToArray() : null;
    }

    /// <summary>Restores <paramref name="state"/> into <paramref name="feature"/>; returns false (restoring nothing) when it is malformed.</summary>
    public static bool TryRestore(InertiaFeature feature, byte[] state)
    {
        if (state.Length == 0)
        {
            return false;
        }

        // A reader, not a JsonDocument: only flash values need a JsonElement (each its own small document).
        try
        {
            var reader = new Utf8JsonReader(state);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            // Validate everything before touching the feature, so malformed state restores nothing.
            List<(string Bag, string Field, string[] Messages)>? errors = null;
            List<(string Key, JsonElement Value)>? flash = null;
            bool clearHistory = false, preserveFragment = false;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                if (reader.ValueTextEquals("errors"u8))
                {
                    Expect(ref reader, JsonTokenType.StartObject);
                    while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                    {
                        var bag = reader.GetString()!;
                        Expect(ref reader, JsonTokenType.StartObject);
                        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                        {
                            var field = reader.GetString()!;
                            Expect(ref reader, JsonTokenType.StartArray);
                            string? first = null;
                            List<string>? many = null;
                            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                            {
                                var text = reader.GetString() ?? "";
                                if (first is null) first = text;
                                else (many ??= [first]).Add(text);
                            }

                            string[] messages = many is not null ? [.. many] : first is null ? [] : [first];
                            (errors ??= []).Add((bag, field, messages));
                        }
                    }
                }
                else if (reader.ValueTextEquals("flash"u8))
                {
                    Expect(ref reader, JsonTokenType.StartObject);
                    while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                    {
                        var key = reader.GetString()!;
                        reader.Read();
                        (flash ??= []).Add((key, JsonElement.ParseValue(ref reader)));
                    }
                }
                else
                {
                    var clear = reader.ValueTextEquals("clearHistory"u8);
                    var preserve = !clear && reader.ValueTextEquals("preserveFragment"u8);
                    reader.Read();
                    clearHistory |= clear && reader.TokenType == JsonTokenType.True;
                    preserveFragment |= preserve && reader.TokenType == JsonTokenType.True;
                    reader.Skip();
                }
            }

            if (reader.TokenType != JsonTokenType.EndObject || reader.Read())
            {
                return false;
            }

            foreach (var (bag, field, messages) in errors ?? [])
            {
                feature.RestoreError(bag, field, messages);
            }

            foreach (var (key, value) in flash ?? [])
            {
                feature.RestoreFlash(key, value);
            }

            feature.RestoreFlags(clearHistory, preserveFragment);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    private static void Expect(ref Utf8JsonReader reader, JsonTokenType type)
    {
        if (!reader.Read() || reader.TokenType != type)
        {
            throw new JsonException();
        }
    }
}
