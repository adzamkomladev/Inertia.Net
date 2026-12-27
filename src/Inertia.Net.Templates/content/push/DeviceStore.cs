using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Inertia.Net.Pwa;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;

// SQLite example for a single deployment. Share the protection key ring across app instances.
internal sealed class DeviceStore(IDataProtectionProvider keys, string database = DeviceStore.DefaultDatabase) : IPushSubscriptionRefreshStore
{
    private readonly IDataProtector _protector = keys.CreateProtector("Inertia.PushDevice.v1");

    internal static readonly TimeSpan Lifetime = TimeSpan.FromHours(8);
    internal const string DefaultDatabase = "devices.db";
    private const int MaxDevices = 10;

    internal static SqliteConnection CreateConnection(string database = DefaultDatabase) =>
        new(new SqliteConnectionStringBuilder { DataSource = database }.ToString());

    internal static SqliteConnection Open(string database)
    {
        var db = CreateConnection(database);
        db.Open();
        using var schema = db.CreateCommand();
        schema.CommandText = """
            CREATE TABLE IF NOT EXISTS sessions (owner TEXT PRIMARY KEY, expires INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS devices (
                installation TEXT PRIMARY KEY, owner TEXT NOT NULL, endpoint TEXT UNIQUE NOT NULL,
                registration TEXT NOT NULL, credentials TEXT NOT NULL, seen INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS devices_owner ON devices(owner);
            """;
        schema.ExecuteNonQuery();
        return db;
    }

    // A login owns a fresh partition. Closing it is permanent, unlike disabling all devices.
    internal static string StartSession(string database = DeviceStore.DefaultDatabase)
    {
        var owner = Guid.NewGuid().ToString();
        using var db = Open(database);
        using var tx = db.BeginTransaction();
        using var sql = db.CreateCommand();
        sql.Transaction = tx;
        sql.CommandText = """
            DELETE FROM sessions WHERE expires<=unixepoch();
            DELETE FROM devices WHERE owner NOT IN (SELECT owner FROM sessions);
            INSERT INTO sessions VALUES ($owner,unixepoch()+$seconds);
            """;
        sql.Parameters.AddWithValue("$owner", owner);
        sql.Parameters.AddWithValue("$seconds", (long)Lifetime.TotalSeconds);
        sql.ExecuteNonQuery();
        tx.Commit();
        return owner;
    }

    internal static bool Active(string owner, string database = DeviceStore.DefaultDatabase)
    {
        using var db = Open(database);
        using var sql = db.CreateCommand();
        sql.CommandText = "SELECT 1 FROM sessions WHERE owner=$owner AND expires>unixepoch()";
        sql.Parameters.AddWithValue("$owner", owner);
        return sql.ExecuteScalar() != null;
    }

    internal static void EndSession(string owner, string database = DeviceStore.DefaultDatabase)
    {
        using var db = Open(database);
        using var tx = db.BeginTransaction();
        using var sql = db.CreateCommand();
        sql.Transaction = tx;
        sql.CommandText = "DELETE FROM sessions WHERE owner=$owner; DELETE FROM devices WHERE owner=$owner";
        sql.Parameters.AddWithValue("$owner", owner);
        sql.ExecuteNonQuery();
        tx.Commit();
    }

    public async Task<PushBinding?> FindAsync(string partition, Guid installation, CancellationToken cancellationToken)
    {
        using var db = Open(database);
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT registration,credentials FROM devices JOIN sessions USING(owner)
            WHERE installation=$id AND owner=$owner AND expires>unixepoch()
            """;
        command.Parameters.AddWithValue("$id", installation.ToString());
        command.Parameters.AddWithValue("$owner", partition);
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new(partition, installation, Guid.Parse(reader.GetString(0)),
            JsonSerializer.Deserialize(_protector.Unprotect(reader.GetString(1)), DeviceJson.Default.PushDevice)!);
    }

    public Task<Guid?> BindAsync(string partition, Guid installation, PushDevice device, CancellationToken cancellationToken)
        => SaveAsync(partition, installation, null, device, cancellationToken);

    public Task<Guid?> RefreshAsync(string partition, Guid installation, Guid registration, PushDevice device, CancellationToken cancellationToken)
        => SaveAsync(partition, installation, registration, device, cancellationToken);

    private async Task<Guid?> SaveAsync(string partition, Guid installation, Guid? expected, PushDevice device, CancellationToken cancellationToken)
    {
        using var db = Open(database);
        using var tx = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.Parameters.AddWithValue("$id", installation.ToString());
        command.Parameters.AddWithValue("$owner", partition);
        command.Parameters.AddWithValue("$endpoint", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(device.Endpoint))));
        // Serialize quota and ownership checks with the write, including a concurrent logout.
        command.Parameters.AddWithValue("$limit", MaxDevices);
        command.CommandText = """
            SELECT 1 FROM sessions WHERE owner=$owner AND expires>unixepoch()
              AND NOT EXISTS (SELECT 1 FROM devices WHERE (installation=$id AND owner<>$owner)
                OR (endpoint=$endpoint AND installation<>$id))
              AND (SELECT COUNT(*) FROM devices WHERE owner=$owner AND installation<>$id) < $limit
            """;
        if (await command.ExecuteScalarAsync(cancellationToken) == null) return null;
        command.CommandText = "SELECT registration,credentials FROM devices WHERE installation=$id";
        var id = Guid.NewGuid();
        using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (await reader.ReadAsync(cancellationToken))
            {
                var current = Guid.Parse(reader.GetString(0));
                if (expected != null && current != expected) return null;
                var stored = JsonSerializer.Deserialize(_protector.Unprotect(reader.GetString(1)), DeviceJson.Default.PushDevice)!;
                if (expected != null) device = device with { Enabled = stored.Enabled };
                if (stored == device) return current;
            }
            else if (expected != null) return null;
        }
        command.CommandText = "INSERT OR REPLACE INTO devices VALUES ($id,$owner,$endpoint,$registration,$credentials,unixepoch())";
        command.Parameters.AddWithValue("$registration", id.ToString());
        command.Parameters.AddWithValue("$credentials", _protector.Protect(JsonSerializer.Serialize(device, DeviceJson.Default.PushDevice)));
        await command.ExecuteNonQueryAsync(cancellationToken);
        tx.Commit();
        return id;
    }

    public async Task RevokeAsync(string partition, Guid? installation, Guid? registration, CancellationToken cancellationToken)
    {
        using var db = Open(database);
        using var command = db.CreateCommand();
        command.CommandText = """
            DELETE FROM devices WHERE owner=$owner AND
            (($id IS NULL AND $registration IS NULL) OR (installation=$id AND registration=$registration))
            """;
        command.Parameters.AddWithValue("$owner", partition);
        command.Parameters.AddWithValue("$id", (object?)installation?.ToString() ?? DBNull.Value);
        command.Parameters.AddWithValue("$registration", (object?)registration?.ToString() ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    internal static List<Guid> Installations(string owner, string database)
    {
        using var db = Open(database);
        using var command = db.CreateCommand();
        command.CommandText = "SELECT installation FROM devices WHERE owner=$owner ORDER BY seen DESC LIMIT $limit";
        command.Parameters.AddWithValue("$limit", MaxDevices);
        command.Parameters.AddWithValue("$owner", owner);
        using var reader = command.ExecuteReader();
        var ids = new List<Guid>();
        while (reader.Read()) ids.Add(Guid.Parse(reader.GetString(0)));
        return ids;
    }
}

[JsonSerializable(typeof(PushDevice))]
internal sealed partial class DeviceJson : JsonSerializerContext;
