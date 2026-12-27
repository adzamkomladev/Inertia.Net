namespace Inertia.Net.Pwa;

/// <summary>VAPID credentials and limits for the application.</summary>
public sealed class PushOptions
{
    /// <summary>Maximum reserved attempts across all partitions per UTC day. Defaults to 1,000.</summary>
    public int MaxAttemptsPerDay { get; set; } = 1000;

    /// <summary>Maximum provider attempts for one event and installation, including retries. Defaults to five.</summary>
    public int MaxAttemptsPerDelivery { get; set; } = 5;

    /// <summary>Maximum distinct installations for an event across all partitions. Defaults to ten.</summary>
    public int MaxDevicesPerEvent { get; set; } = 10;

    /// <summary>Maximum new event IDs per partition in a rolling minute. Defaults to ten.</summary>
    public int MaxEventsPerPartitionPerMinute { get; set; } = 10;

    /// <summary>Limit from first reservation to expiry, between one second and one day. Defaults to five minutes.</summary>
    public TimeSpan MaxDeliveryLifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Maximum simultaneous send operations in this application. Defaults to eight.</summary>
    public int MaxConcurrentSends { get; set; } = 8;

    /// <summary>Maximum senders waiting for a slot. Defaults to 100. Set to zero to refuse immediately.</summary>
    public int MaxQueuedSends { get; set; } = 100;

    /// <summary>Maximum subscription PUTs admitted per partition per minute. Defaults to 30.</summary>
    public int MaxEnrollmentWritesPerPartitionPerMinute { get; set; } = 30;

    /// <summary>Maximum new installation attempts per partition in a fixed 24-hour window. Defaults to ten.</summary>
    public int MaxNewInstallationsPerPartitionPerDay { get; set; } = 10;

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

/// <summary>Optional atomic credential refresh for an existing installation.</summary>
public interface IPushSubscriptionRefreshStore : IPushSubscriptionStore
{
    /// <summary>
    /// Check the owner and registration in the write transaction, preserve the current enabled preference
    /// and return the new registration ID. Return null on a mismatch. Never create a missing installation.
    /// </summary>
    Task<Guid?> RefreshAsync(string partition, Guid installation, Guid registration, PushDevice device, CancellationToken cancellationToken);
}

/// <summary>Optional additional daily limit shared by workers and application instances.</summary>
public interface IPushDailyBudget
{
    /// <summary>
    /// Atomically reserve one attempt against the UTC day in durable storage. Return false at capacity.
    /// Throw on storage failure. The sender propagates errors without contacting the provider.
    /// </summary>
    ValueTask<bool> TryReserveAsync(DateOnly utcDay, int maxAttempts, CancellationToken cancellationToken);
}

/// <summary>Which local policy stopped a delivery before a provider request.</summary>
public enum PushLimit
{
    /// <summary>No policy stopped this delivery.</summary>
    None,
    /// <summary>The event has exhausted its attempts for this installation.</summary>
    DeliveryAttempts,
    /// <summary>The UTC daily budget has been spent.</summary>
    DailyAttempts,
    /// <summary>The event has reached its installation limit.</summary>
    DevicesPerEvent,
    /// <summary>The partition has reached its rolling event limit.</summary>
    EventRate,
    /// <summary>Less than one second remains for this event.</summary>
    Expired,
    /// <summary>The application has no more waiting slots.</summary>
    QueueCapacity
}

/// <summary>Result of one attempt. Acceptance by a provider does not establish delivery.</summary>
public sealed record PushResult(int Status, TimeSpan? RetryAfter = null)
{
    /// <summary>Reason for a local refusal. A provider response always has <see cref="PushLimit.None"/>.</summary>
    public PushLimit Limit { get; internal init; }

    /// <summary>Whether a job may retry within its original expiry.</summary>
    public bool Transient => Limit == PushLimit.None ? Status is 408 or 429 or >= 500 : RetryAfter.HasValue;
}

/// <summary>One bounded attempt to notify an authorized inbox subscriber.</summary>
public interface IInboxPushSender
{
    /// <summary>Recheck the binding and preference before sending. The host owns job authorization and scheduling.</summary>
    Task<PushResult> SendAsync(PushBinding binding, Guid eventId, int unread, DateTimeOffset expires, CancellationToken cancellationToken);
}
