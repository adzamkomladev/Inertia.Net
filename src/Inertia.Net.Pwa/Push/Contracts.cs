namespace Inertia.Net.Pwa;

/// <summary>VAPID credentials for the current sending key.</summary>
public sealed class PushOptions
{
    /// <summary>Contact mailto or HTTPS URI.</summary>
    public string? Subject { get; set; }
    /// <summary>Public base64url application server key.</summary>
    public string? PublicKey { get; set; }
    /// <summary>Private base64url key. Load from the host secret store.</summary>
    public string? PrivateKey { get; set; }
    /// <summary>Change on rotation to force reconciliation.</summary>
    public string KeyId { get; set; } = "1";
}

/// <summary>Private device credentials. Protect at rest and never log.</summary>
public sealed record PushDevice(string Endpoint, string P256dh, string Auth, string KeyId, bool Enabled = true)
{
    /// <inheritdoc/>
    public override string ToString() => nameof(PushDevice);
}

/// <summary>One authorized installation. Change the registration ID whenever credentials or preferences change.</summary>
public sealed record PushBinding(string Partition, Guid Installation, Guid Registration, PushDevice Device)
{
    /// <inheritdoc/>
    public override string ToString() => nameof(PushBinding);
}

/// <summary>Application-owned durable, tenant-aware device registry.</summary>
public interface IPushSubscriptionStore
{
    /// <summary>Bind atomically and idempotently. Reject ownership changes and duplicate endpoints with null.</summary>
    Task<Guid?> BindAsync(string partition, Guid installation, PushDevice device, CancellationToken cancellationToken);
    /// <summary>Return only the current registration for an authorized owner.</summary>
    Task<PushBinding?> FindAsync(string partition, Guid installation, CancellationToken cancellationToken);
    /// <summary>Retire only this version. Passing null for both IDs revokes all installations for the partition.</summary>
    Task RevokeAsync(string partition, Guid? installation, Guid? registration, CancellationToken cancellationToken);
}

/// <summary>Result of one attempt. Acceptance by a provider does not establish delivery.</summary>
public sealed record PushResult(int Status, TimeSpan? RetryAfter = null)
{
    /// <summary>Whether a job may retry within its original expiry.</summary>
    public bool Transient => Status is 408 or 429 or >= 500;
}

/// <summary>One bounded attempt to notify an authorized inbox subscriber.</summary>
public interface IInboxPushSender
{
    /// <summary>Recheck the binding and preference before sending. The host owns job authorization and scheduling.</summary>
    Task<PushResult> SendAsync(PushBinding binding, Guid eventId, int unread, DateTimeOffset expires, CancellationToken cancellationToken);
}
