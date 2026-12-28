using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;

namespace Inertia.Net.Pwa;

/// <summary>Configuration for one mounted application. Paths are relative to its PathBase.</summary>
public sealed class InertiaPwaOptions
{
    /// <summary>Full application name.</summary>
    public string Name { get; set; } = "Inertia";
    /// <summary>Home screen name.</summary>
    public string? ShortName { get; set; }
    /// <summary>Browser theme color.</summary>
    public string ThemeColor { get; set; } = "#0f172a";
    /// <summary>Manifest icon directory under the mount, without leading slash.</summary>
    public string IconDirectory { get; set; } = "icons";
    /// <summary>Customize the public manifest, for example to add shortcuts or share targets.</summary>
    public Action<JsonObject>? CustomizeManifest { get; set; }
    /// <summary>Resolve an authenticated, opaque partition unique to tenant, user and login generation.</summary>
    public Func<HttpContext, string?>? Partition { get; set; }

    /// <summary>Maximum sync PUTs admitted per partition per minute. Defaults to 120.</summary>
    public int MaxSyncWritesPerPartitionPerMinute { get; set; } = 120;

    /// <summary>Allow a sync client requesting return=representation to receive the authorized view after a write.</summary>
    public bool ReturnSyncSnapshot { get; set; }

    /// <summary>When set, refuse to start unless IPwaBudgetMonitor.PolicyId matches this deployment value.</summary>
    public string? ExpectedLimitPolicy { get; set; }

    internal HashSet<string> Views { get; } = new(StringComparer.Ordinal);
    internal bool Offline { get; private set; }
    internal bool Sync { get; private set; }
    internal PushOptions? Push { get; private set; }
    internal bool Private => Views.Count != 0 || Push != null;

    /// <summary>Allow named projections from the application's store. An empty set needs only public static files.</summary>
    public void EnableOffline(params string[] views)
    {
        Offline = true;
        foreach (var view in views)
        {
            if (string.IsNullOrEmpty(view) || !view.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            {
                throw new ArgumentException("Expected a simple view name.", nameof(views));
            }
            Views.Add(view);
        }
    }

    /// <summary>Accept versioned writes to the registered views through the application's receipt store.</summary>
    public void EnableBackgroundSync() => Sync = true;

    /// <summary>Enable subscription management and a server-side sender.</summary>
    public void EnablePushNotifications(Action<PushOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        Push = new();
        configure(Push);
    }

    internal JsonObject Manifest(PathString path)
    {
        var root = path.ToUriComponent().TrimEnd('/') + "/";
        JsonObject Icon(int size, string purpose) => new()
        {
            ["src"] = $"{root}{IconDirectory}/{size}.png", ["sizes"] = $"{size}x{size}",
            ["type"] = "image/png", ["purpose"] = purpose
        };
        var manifest = new JsonObject
        {
            ["name"] = Name, ["short_name"] = ShortName ?? Name,
            ["id"] = root, ["scope"] = root, ["start_url"] = root,
            ["display"] = "standalone", ["theme_color"] = ThemeColor, ["background_color"] = "#ffffff",
            ["icons"] = new JsonArray(Icon(192, "any"), Icon(512, "any"), Icon(512, "maskable"))
        };
        CustomizeManifest?.Invoke(manifest);
        return manifest;
    }
}

/// <summary>Explicit projection and strong entity tag. Never include a page, credentials or session tokens.</summary>
public sealed record OfflineSnapshot(JsonElement Data, string ETag);

/// <summary>Authenticated update with a stable operation ID for retries.</summary>
public sealed record OfflineCommand(string Partition, string View, string Key, Guid OperationId, string ExpectedTag, JsonElement Data);

/// <summary>Result of an authorized atomic write or receipt lookup.</summary>
public enum SyncResult
{
    /// <summary>Durably applied or an identical retry.</summary>
    Accepted = 204,
    /// <summary>Access denied.</summary>
    Forbidden = 403,
    /// <summary>Operation ID reused for different content.</summary>
    Conflict = 409,
    /// <summary>The record has changed.</summary>
    Stale = 412,
    /// <summary>Validation failed.</summary>
    Invalid = 422
}

/// <summary>Scoped store. Reauthorize each access and return only explicitly selected fields.</summary>
public interface IOfflineStore
{
    /// <summary>Return the authorized projection or null.</summary>
    Task<OfflineSnapshot?> ReadAsync(string partition, string view, string key, CancellationToken cancellationToken);
}

/// <summary>Application transaction boundary for registered commands.</summary>
public interface IOfflineCommandStore
{
    /// <summary>Check the bound receipt before the revision. Commit the receipt and update together.</summary>
    Task<SyncResult> ApplyAsync(OfflineCommand command, CancellationToken cancellationToken);
}
