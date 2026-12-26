using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Inertia.Net.Pwa;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;

// SQLite example for a single deployment. Share the protection key ring across app instances.
internal sealed class DeviceStore(IDataProtectionProvider keys) : IPushSubscriptionStore
{
    private readonly IDataProtector _protector = keys.CreateProtector("Inertia.PushDevice.v1");

    private static SqliteConnection Open()
    {
        var db = new SqliteConnection("Data Source=devices.db");
        db.Open();
        using var schema = db.CreateCommand();
        schema.CommandText = """
            CREATE TABLE IF NOT EXISTS devices (
                installation TEXT PRIMARY KEY, owner TEXT NOT NULL, endpoint TEXT UNIQUE NOT NULL,
                registration TEXT NOT NULL, credentials TEXT NOT NULL, seen INTEGER NOT NULL);
            """;
        schema.ExecuteNonQuery();
        return db;
    }

    public async Task<PushBinding?> FindAsync(string partition, Guid installation, CancellationToken cancellationToken)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT registration,credentials FROM devices WHERE installation=$id AND owner=$owner";
        command.Parameters.AddWithValue("$id", installation.ToString());
        command.Parameters.AddWithValue("$owner", partition);
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new(partition, installation, Guid.Parse(reader.GetString(0)),
            JsonSerializer.Deserialize(_protector.Unprotect(reader.GetString(1)), DeviceJson.Default.PushDevice)!);
    }

    public async Task<Guid?> BindAsync(string partition, Guid installation, PushDevice device, CancellationToken cancellationToken)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.Parameters.AddWithValue("$id", installation.ToString());
        command.Parameters.AddWithValue("$owner", partition);
        command.Parameters.AddWithValue("$endpoint", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(device.Endpoint))));
        command.CommandText = """
            SELECT COUNT(*) FROM devices WHERE (installation=$id AND owner<>$owner)
                OR (endpoint=$endpoint AND installation<>$id)
            """;
        if ((long)(await command.ExecuteScalarAsync(cancellationToken))! != 0) return null;
        command.CommandText = "SELECT registration,credentials FROM devices WHERE installation=$id";
        var id = Guid.NewGuid();
        using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (await reader.ReadAsync(cancellationToken) &&
                JsonSerializer.Deserialize(_protector.Unprotect(reader.GetString(1)), DeviceJson.Default.PushDevice) == device)
                id = Guid.Parse(reader.GetString(0));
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
        using var db = Open();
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

    internal static List<Guid> Installations(string owner)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT installation FROM devices WHERE owner=$owner";
        command.Parameters.AddWithValue("$owner", owner);
        using var reader = command.ExecuteReader();
        var ids = new List<Guid>();
        while (reader.Read()) ids.Add(Guid.Parse(reader.GetString(0)));
        return ids;
    }
}

[JsonSerializable(typeof(PushDevice))]
internal sealed partial class DeviceJson : JsonSerializerContext;
