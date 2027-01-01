using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

namespace Inertia.Net.Pwa;

/// <summary>Registration, isolation and endpoint routing for the companion.</summary>
public static class InertiaPwaExtensions
{
    /// <summary>Register the selected capabilities. Use the same antiforgery header configuration as the host.</summary>
    public static IServiceCollection AddInertiaPwa(this IServiceCollection services, Action<InertiaPwaOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var options = new InertiaPwaOptions();
        configure(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Name);
        if (options.Private && options.Partition == null || options.Sync && options.Views.Count == 0)
        {
            throw new InvalidOperationException("Private PWA APIs require a partition resolver. Sync requires a registered view.");
        }
        if (options.Private) services.AddAntiforgery();
        if (options.Sync) ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxSyncWritesPerPartitionPerMinute);
        if (options.Sync || options.Push != null) services.AddSingleton<WriteLimits>();
        if (options.Push is { } push)
        {
            InboxSender.Validate(push);
            services.AddSingleton(push);
            services.AddSingleton<PushBudget>();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(push.MaxEnrollmentWritesPerPartitionPerMinute);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(push.MaxNewInstallationsPerPartitionPerDay);
            services.AddSingleton(_ => new PushTransport(push.MaxConcurrentSends));
            services.AddScoped<IInboxPushSender, InboxSender>();
        }
        services.AddSingleton<IPwaBudgetMonitor, BudgetMonitor>();
        if (options.ExpectedLimitPolicy != null) services.AddHostedService<ValidateLimitPolicy>();
        return services.AddSingleton(options);
    }

    /// <summary>Exclude these paths from page and flash middleware after UsePathBase. Serve static files first.</summary>
    public static bool IsInertiaPwaRequest(this HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var path = context.Request.Path;
        return path.StartsWithSegments("/pwa") || path.StartsWithSegments("/manifest.webmanifest")
            || path.StartsWithSegments("/sw.js") || path.StartsWithSegments("/icons");
    }

    /// <summary>Expose public metadata and the explicitly enabled API routes under the current application mount.</summary>
    public static IEndpointConventionBuilder MapInertiaPwa(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var options = endpoints.ServiceProvider.GetRequiredService<InertiaPwaOptions>();
        var registrations = endpoints.ServiceProvider.GetRequiredService<IServiceProviderIsService>();
        void Require<T>()
        {
            if (!registrations.IsService(typeof(T))) throw new InvalidOperationException($"Register {typeof(T).Name} before mapping PWA endpoints.");
        }
        if (options.Views.Count > 0) Require<IOfflineStore>();
        if (options.Sync) Require<IOfflineCommandStore>();
        if (options.Push != null) Require<IPushSubscriptionStore>();

        endpoints.MapGet("/manifest.webmanifest", (RequestDelegate)(async context =>
        {
            context.Response.Headers.CacheControl = "no-cache";
            await context.Response.WriteAsJsonAsync(options.Manifest(context.Request.PathBase), PwaJson.Default.JsonObject,
                "application/manifest+json", context.RequestAborted).ConfigureAwait(false);
        })).AllowAnonymous();

        if (options.Offline || options.Push != null)
        {
            endpoints.MapGet("/sw.js", (RequestDelegate)(async context =>
            {
                var files = context.RequestServices.GetRequiredService<IWebHostEnvironment>().WebRootFileProvider;
                var worker = files.GetFileInfo("sw.js");
                context.Response.Headers.CacheControl = "no-cache";
                context.Response.Headers.XContentTypeOptions = "nosniff";
                if (!worker.Exists || worker.IsDirectory)
                {
                    context.Response.StatusCode = 404;
                    return;
                }
                context.Response.ContentType = "text/javascript";
                await context.Response.SendFileAsync(worker, context.RequestAborted).ConfigureAwait(false);
            })).AllowAnonymous();
        }
        var group = endpoints.MapGroup("/pwa");
        group.Map("/{**path}", (RequestDelegate)(context => DispatchAsync(context, options)));
        return group;
    }

    private static async Task DispatchAsync(HttpContext http, InertiaPwaOptions options)
    {
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        int status;
        try
        {
            status = await HandleAsync(http, options).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            status = 400;
        }
        if (status == 0) return;
        http.Response.StatusCode = status;
        if (status >= 400)
        {
            await WriteAsync(http, new JsonObject { ["status"] = status }).ConfigureAwait(false);
        }
    }

    private static Task WriteAsync(HttpContext http, JsonObject result) =>
        http.Response.WriteAsJsonAsync(result, PwaJson.Default.JsonObject, cancellationToken: http.RequestAborted);

    private static async Task<int> HandleAsync(HttpContext http, InertiaPwaOptions options)
    {
        var request = http.Request;
        var path = ((string?)request.RouteValues["path"] ?? "").Split('/');
        if (request.Headers.ContainsKey("X-Inertia")) return 400;
        var session = path is ["session"] && options.Private;
        var subscriptions = path is ["subscriptions"] or ["subscriptions", _] or ["subscriptions", _, "refresh"] && options.Push != null;
        var view = path is ["views", _, _] && options.Views.Contains(path[1]) && path[2].Length is > 0 and <= 128;
        if (!session && !subscriptions && !view) return 404;
        var partition = options.Partition!(http);
        if (http.User.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(partition)) return 401;
        var services = http.RequestServices;
        var csrf = services.GetRequiredService<IAntiforgery>();
        var token = http.RequestAborted;
        var get = HttpMethods.IsGet(request.Method);
        if (session)
        {
            if (!get) return 405;
            var pair = csrf.GetAndStoreTokens(http);
            await WriteAsync(http, new JsonObject
            {
                ["partition"] = partition, ["token"] = pair.RequestToken, ["header"] = pair.HeaderName,
                ["publicKey"] = options.Push?.PublicKey, ["keyId"] = options.Push?.KeyId
            }).ConfigureAwait(false);
            return 0;
        }
        if (request.Headers["X-Pwa-Partition"].ToString() != partition) return 403;
        if (!get)
        {
            if (!HttpMethods.IsPut(request.Method) && !(subscriptions && HttpMethods.IsDelete(request.Method))) return 405;
            if (request.HasFormContentType || !await csrf.IsRequestValidAsync(http).ConfigureAwait(false)) return 419;
        }
        if (subscriptions) return await SubscriptionAsync(http, partition, path, options.Push!).ConfigureAwait(false);
        if (get)
        {
            var record = await services.GetRequiredService<IOfflineStore>().ReadAsync(partition, path[1], path[2], token).ConfigureAwait(false);
            if (record == null) return 404;
            http.Response.Headers.ETag = record.ETag;
            if (request.Headers.ContainsKey(HeaderNames.IfNoneMatch) &&
                request.GetTypedHeaders().IfNoneMatch.Any(candidate => candidate == EntityTagHeaderValue.Any ||
                    candidate.Tag.Equals(record.ETag, StringComparison.Ordinal))) return 304;
            await http.Response.WriteAsJsonAsync(record.Data, PwaJson.Default.JsonElement, cancellationToken: token).ConfigureAwait(false);
            return 0;
        }
        if (!options.Sync) return 405;
        if (!Guid.TryParseExact(request.Headers["X-Operation-Id"], "D", out var id) || id == Guid.Empty ||
            !EntityTagHeaderValue.TryParse(request.Headers.IfMatch.ToString(), out var tag) || tag.IsWeak || tag.Tag == "*") return 400;
        if (!request.HasJsonContentType()) return 415;
        if (!await services.GetRequiredService<WriteLimits>().AllowAsync(http, partition, WriteKind.Sync).ConfigureAwait(false))
        {
            http.Response.Headers["X-Pwa-Limit"] = "sync-partition";
            return 429;
        }
        var body = await BodyAsync(request, token).ConfigureAwait(false);
        if (body == null) return 413;
        if (body.Value.ValueKind != JsonValueKind.Object || !body.Value.TryGetProperty("schema", out var schema) ||
            schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var version) || version != 1 ||
            !body.Value.TryGetProperty("data", out var fields) || fields.ValueKind != JsonValueKind.Object) return 422;
        var command = new OfflineCommand(partition, path[1], path[2], id, tag.ToString(), fields);
        var result = await services.GetRequiredService<IOfflineCommandStore>().ApplyAsync(command, token).ConfigureAwait(false);
        if (result != SyncResult.Accepted) return (int)result;
        http.Response.Headers["X-Operation-Id"] = id.ToString();
        if (!options.ReturnSyncSnapshot || !request.Headers.GetCommaSeparatedValues("Prefer")
            .Contains("return=representation", StringComparer.OrdinalIgnoreCase)) return 204;

        // A receipt can predate intervening edits. Read with current authorization, including on an identical replay.
        var current = await services.GetRequiredService<IOfflineStore>().ReadAsync(partition, path[1], path[2], token).ConfigureAwait(false);
        if (current == null || current.Data.ValueKind != JsonValueKind.Object ||
            !EntityTagHeaderValue.TryParse(current.ETag, out var revision) || revision.IsWeak || revision.Tag == "*") return 204;
        // The PUT body is a command, not the stored representation. Its response must not carry an HTTP validator.
        http.Response.Headers["Preference-Applied"] = "return=representation";
        await http.Response.WriteAsJsonAsync(new SyncSnapshot(1, current.ETag, current.Data),
            PwaJson.Default.SyncSnapshot, cancellationToken: token).ConfigureAwait(false);
        return 0;
    }

    internal static async Task<JsonElement?> BodyAsync(HttpRequest request, CancellationToken token)
    {
        const int Limit = 32768;
        if (request.ContentLength > Limit) return null;
        // Hold only a small rental for a slow chunked request. Keep the overflow probe out of the 64 KiB pool bucket.
        var capacity = (int)Math.Min((request.ContentLength ?? 1024) + 1, Limit);
        var buffer = ArrayPool<byte>.Shared.Rent(capacity);
        capacity = Math.Min(buffer.Length, Limit);
        try
        {
            var length = await request.Body.ReadAtLeastAsync(buffer.AsMemory(0, capacity), capacity, false, token).ConfigureAwait(false);
            if (length == capacity && capacity < Limit)
            {
                var larger = ArrayPool<byte>.Shared.Rent(Limit);
                buffer.AsSpan(0, length).CopyTo(larger);
                ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
                buffer = larger;
                length += await request.Body.ReadAtLeastAsync(buffer.AsMemory(length, Limit - length), Limit - length, false, token)
                    .ConfigureAwait(false);
            }
            if (length == Limit && await request.Body.ReadAsync(new byte[1], token).ConfigureAwait(false) != 0) return null;
            return JsonSerializer.Deserialize(buffer.AsSpan(0, length), PwaJson.Default.JsonElement);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    private static async Task<int> SubscriptionAsync(HttpContext http, string partition, string[] path, PushOptions options)
    {
        var request = http.Request;
        var token = http.RequestAborted;
        var store = http.RequestServices.GetRequiredService<IPushSubscriptionStore>();
        if (path.Length == 3 && !HttpMethods.IsPut(request.Method)) return 405;
        if (path.Length == 1)
        {
            if (!HttpMethods.IsDelete(request.Method)) return 405;
            await store.RevokeAsync(partition, null, null, token).ConfigureAwait(false);
            return 204;
        }
        if (!Guid.TryParseExact(path[1], "D", out var installation) || installation == Guid.Empty) return 400;
        if (HttpMethods.IsDelete(request.Method))
        {
            if (!Guid.TryParseExact(request.Headers["X-Registration-Id"], "D", out var registration)) return 400;
            await store.RevokeAsync(partition, installation, registration, token).ConfigureAwait(false);
            return 204;
        }
        if (HttpMethods.IsGet(request.Method))
        {
            var binding = await store.FindAsync(partition, installation, token).ConfigureAwait(false);
            if (binding == null) return 404;
            http.Response.Headers.ETag = $"\"{binding.Registration}\"";
            var credentials = string.Join('\n', binding.Device.Endpoint, binding.Device.P256dh, binding.Device.Auth);
            await WriteAsync(http, new JsonObject
            {
                ["canRefresh"] = store is IPushSubscriptionRefreshStore,
                ["fingerprint"] = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(credentials))),
                ["registration"] = binding.Registration, ["enabled"] = binding.Device.Enabled, ["keyId"] = binding.Device.KeyId
            }).ConfigureAwait(false);
            return 0;
        }
        if (!request.HasJsonContentType()) return 415;
        var limits = http.RequestServices.GetRequiredService<WriteLimits>();
        if (!await limits.AllowAsync(http, partition, WriteKind.Enrollment).ConfigureAwait(false)) return 429;
        var body = await BodyAsync(request, token).ConfigureAwait(false);
        if (body == null) return 413;
        var device = body.Value.Deserialize(PwaJson.Default.PushDevice);
        if (device == null || !InboxSender.ValidDevice(device, options)) return 422;
        Guid? id;
        if (path.Length == 3 || request.Headers.ContainsKey(HeaderNames.IfMatch))
        {
            if (store is not IPushSubscriptionRefreshStore refresh ||
                !EntityTagHeaderValue.TryParse(request.Headers.IfMatch.ToString(), out var tag) || tag.IsWeak ||
                !Guid.TryParseExact(HeaderUtilities.RemoveQuotes(tag.Tag).Value, "D", out var expected)) return 412;
            id = await refresh.RefreshAsync(partition, installation, expected, device, token).ConfigureAwait(false);
            if (id == null) return 412;
        }
        else
        {
            // Existing installations can still update their preferences at the new-device limit.
            if (await store.FindAsync(partition, installation, token).ConfigureAwait(false) == null &&
                !await limits.AllowAsync(http, partition, WriteKind.NewInstallation).ConfigureAwait(false)) return 429;
            id = await store.BindAsync(partition, installation, device, token).ConfigureAwait(false);
            if (id == null) return 409;
        }
        http.Response.Headers.ETag = $"\"{id.Value}\"";
        await WriteAsync(http, new JsonObject { ["registration"] = id.Value }).ConfigureAwait(false);
        return 0;
    }
}

internal enum WriteKind { Sync, Enrollment, NewInstallation }

internal sealed class WriteLimits(InertiaPwaOptions options, SharedLimits? shared = null) : IDisposable
{
    private static TimeSpan Window(WriteKind kind) =>
        kind == WriteKind.NewInstallation ? TimeSpan.FromDays(1) : TimeSpan.FromMinutes(1);

    private static int Maximum(InertiaPwaOptions options, WriteKind kind) => kind switch
    {
        WriteKind.Sync => options.MaxSyncWritesPerPartitionPerMinute,
        WriteKind.Enrollment => options.Push!.MaxEnrollmentWritesPerPartitionPerMinute,
        _ => options.Push!.MaxNewInstallationsPerPartitionPerDay
    };

    private readonly PartitionedRateLimiter<(string Partition, WriteKind Kind)> _limiter =
        PartitionedRateLimiter.Create<(string Partition, WriteKind Kind), (string, WriteKind)>(key =>
            RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
            {
                Window = Window(key.Kind),
                PermitLimit = Maximum(options, key.Kind),
                QueueLimit = 0
            }));

    internal async ValueTask<bool> AllowAsync(HttpContext http, string partition, WriteKind kind)
    {
        // Bound traffic to shared storage even during an outage.
        using var lease = _limiter.AttemptAcquire((partition, kind));
        var retry = Window(kind);
        if (lease.IsAcquired)
        {
            if (shared == null) return true;
            retry = await shared.ReserveWriteAsync(partition, kind, Maximum(options, kind), retry, http.RequestAborted)
                .ConfigureAwait(false);
            if (retry == TimeSpan.Zero) return true;
        }
        http.Response.Headers.RetryAfter = Math.Ceiling(retry.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return false;
    }

    public void Dispose() => _limiter.Dispose();
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(JsonObject))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(PushDevice))]
[JsonSerializable(typeof(InboxNotification))]
[JsonSerializable(typeof(SyncSnapshot))]
[JsonSerializable(typeof(DeliveryEvent))]
[JsonSerializable(typeof(WriteWindow))]
[JsonSerializable(typeof(Queue<DateTimeOffset>), TypeInfoPropertyName = "RecentEvents")]
internal sealed partial class PwaJson : JsonSerializerContext;

internal sealed record SyncSnapshot(int Schema, string Revision, JsonElement Data);
internal sealed record InboxNotification(int V, string Kind, Guid EventId, int Unread);
