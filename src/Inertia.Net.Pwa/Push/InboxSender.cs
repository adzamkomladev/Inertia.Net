using System.Buffers.Text;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;

namespace Inertia.Net.Pwa;

// A dedicated client avoids logging endpoint URLs through factory handlers or propagating activity headers.
internal sealed class PushTransport(HttpMessageHandler handler) : IDisposable
{
    internal PushTransport() : this(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ActivityHeadersPropagator = null,
        MaxConnectionsPerServer = 8,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectCallback = ConnectAsync
    }) { }

    internal HttpClient Client { get; } = new(handler) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 16384 };
    public void Dispose() => Client.Dispose();

    // Connect to the checked address, leaving TLS host verification to SocketsHttpHandler.
    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, token).ConfigureAwait(false);
        var allowed = addresses.Where(IsPublic).ToArray();
        if (allowed.Length == 0) throw new HttpRequestException("No public provider address.");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, 443, token).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    internal static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var bytes = address.GetAddressBytes();
        if (bytes.Length == 16) return bytes[0] is >= 0x20 and <= 0x3f && bytes is not [32, 1, 13, 184, ..] and not [32, 2, ..];
        return bytes is not [0 or 10 or 127 or >= 224, ..] and not [100, >= 64 and <= 127, ..]
            and not [169, 254, ..] and not [172, >= 16 and <= 31, ..] and not [192, 0 or 168, ..]
            and not [198, 18 or 19 or 51, ..] and not [203, 0, 113, ..];
    }
}

internal sealed class InboxSender(PushOptions options, IPushSubscriptionStore store, PushTransport transport) : IInboxPushSender
{
    private static readonly Meter Meter = new("Inertia.Net.Pwa");
    private static readonly Counter<long> Attempts = Meter.CreateCounter<long>("inertia.pwa.push.attempts");

    internal static void Validate(PushOptions options)
    {
        if (!Uri.TryCreate(options.Subject, UriKind.Absolute, out var contact) || contact.Scheme is not ("mailto" or "https")
            || string.IsNullOrWhiteSpace(options.KeyId) || !PublicKey(options.PublicKey)
            || !Key(options.PrivateKey, 32, out var secret))
        {
            throw new InvalidOperationException("Set a VAPID contact, key ID and valid key pair.");
        }
        using var key = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = secret });
        var point = key.ExportParameters(false).Q;
        if (Base64Url.EncodeToString([4, .. point.X!, .. point.Y!]) != options.PublicKey)
            throw new InvalidOperationException("VAPID key pair does not match.");
    }

    private static bool Key(string? value, int length, out byte[] bytes)
    {
        bytes = new byte[length];
        return value != null && value.Length == (length * 8 + 5) / 6 && Base64Url.TryDecodeFromChars(value, bytes, out var written)
            && written == length && Base64Url.EncodeToString(bytes) == value;
    }

    private static bool PublicKey(string? value)
    {
        if (!Key(value, 65, out var bytes) || bytes[0] != 4) return false;
        try
        {
            using var key = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = bytes[1..33], Y = bytes[33..] }
            });
            return true;
        }
        catch (CryptographicException) { return false; }
    }

    internal static bool ValidDevice(PushDevice device, PushOptions options) =>
        device.KeyId == options.KeyId && device.Endpoint is { Length: <= 4096 } &&
        Uri.TryCreate(device.Endpoint, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Port == 443 &&
        uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 && uri.AbsolutePath.Length > 1 &&
        uri.AbsoluteUri == device.Endpoint && uri.IdnHost is "fcm.googleapis.com" or "updates.push.services.mozilla.com" or "web.push.apple.com" &&
        PublicKey(device.P256dh) && Key(device.Auth, 16, out _);

    public async Task<PushResult> SendAsync(PushBinding binding, Guid eventId, int unread, DateTimeOffset expires, CancellationToken cancellationToken)
    {
        var current = await store.FindAsync(binding.Partition, binding.Installation, cancellationToken).ConfigureAwait(false);
        if (current != binding || !binding.Device.Enabled) return new(403);
        var device = binding.Device;
        if (!ValidDevice(device, options) || unread < 0 || eventId == Guid.Empty) return new(400);
        var ttl = (expires - DateTimeOffset.UtcNow).TotalSeconds;
        if (ttl < 1) return new(408);
        var payload = JsonSerializer.Serialize(new InboxNotification(1, "inbox", eventId, unread), PwaJson.Default.InboxNotification);
        var message = new PushMessage(payload) { TimeToLive = (int)Math.Min(ttl, 86400), Topic = "inbox" };
        var subscription = new PushSubscription { Endpoint = device.Endpoint, Keys = new Dictionary<string, string>() };
        subscription.SetKey(PushEncryptionKeyName.P256DH, device.P256dh);
        subscription.SetKey(PushEncryptionKeyName.Auth, device.Auth);
        var client = new PushServiceClient(transport.Client) { AutoRetryAfter = false };
        using var auth = new VapidAuthentication(options.PublicKey, options.PrivateKey) { Subject = options.Subject };
        PushResult result;
        try
        {
            await client.RequestPushMessageDeliveryAsync(subscription, message, auth, VapidAuthenticationScheme.Vapid, cancellationToken).ConfigureAwait(false);
            result = new(201);
        }
        catch (PushServiceClientException error)
        {
            if ((int)error.StatusCode is 404 or 410)
            {
                await store.RevokeAsync(binding.Partition, binding.Installation, binding.Registration, cancellationToken).ConfigureAwait(false);
            }
            var retry = error.Headers?.RetryAfter;
            result = new((int)error.StatusCode, retry?.Delta ?? retry?.Date - DateTimeOffset.UtcNow);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { result = new(408); }
        catch (HttpRequestException) { result = new(503); }
        Attempts.Add(1, new KeyValuePair<string, object?>("status", result.Status));
        return result;
    }
}
