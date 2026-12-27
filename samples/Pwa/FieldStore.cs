using System.Text.Json;
using System.Text.Json.Nodes;
using Inertia.Net.Pwa;
using Microsoft.Data.Sqlite;

internal sealed class FieldStore : IOfflineStore, IOfflineCommandStore
{
    // Session, device, receipt and job decisions share one SQLite transaction boundary.
    internal const string Database = "inspections.db";

    internal static SqliteConnection Open(string database = Database)
    {
        var db = DeviceStore.Open(database);
        using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS notes(owner TEXT PRIMARY KEY, version INTEGER, body TEXT);
            CREATE TABLE IF NOT EXISTS receipts(id TEXT PRIMARY KEY, owner TEXT, base TEXT, body TEXT, created INTEGER);
            CREATE INDEX IF NOT EXISTS receipts_owner ON receipts(owner);
            CREATE TABLE IF NOT EXISTS limits(owner TEXT, kind TEXT, minute INTEGER, used INTEGER, PRIMARY KEY(owner, kind));
            CREATE TABLE IF NOT EXISTS delivery_budget(day INTEGER PRIMARY KEY, attempts INTEGER);
            CREATE TABLE IF NOT EXISTS inbox(id TEXT PRIMARY KEY, owner TEXT, created INTEGER);
            CREATE TABLE IF NOT EXISTS jobs(id TEXT, owner TEXT, device TEXT, registration TEXT, expires INTEGER,
                attempts INTEGER DEFAULT 0, due INTEGER DEFAULT 0, PRIMARY KEY(id, device));
            """;
        command.ExecuteNonQuery();
        return db;
    }

    internal static void Prune()
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var sql = db.CreateCommand();
        sql.Transaction = tx;
        sql.CommandText = """
            DELETE FROM notes WHERE owner NOT IN (SELECT owner FROM sessions);
            DELETE FROM receipts WHERE owner NOT IN (SELECT owner FROM sessions);
            DELETE FROM limits WHERE owner NOT IN (SELECT owner FROM sessions);
            DELETE FROM inbox WHERE owner NOT IN (SELECT owner FROM sessions);
            DELETE FROM jobs WHERE owner NOT IN (SELECT owner FROM sessions) OR expires<=unixepoch();
            DELETE FROM delivery_budget WHERE day<unixepoch()/86400;
            """;
        sql.ExecuteNonQuery();
        tx.Commit();
    }

    internal static bool TryWrite(string owner, bool subscription)
    {
        using var db = Open();
        using var sql = db.CreateCommand();
        sql.CommandText = """
            INSERT INTO limits SELECT $owner,$kind,unixepoch()/60,1 FROM sessions WHERE owner=$owner AND expires>unixepoch()
            ON CONFLICT(owner,kind) DO UPDATE SET minute=excluded.minute,
                used=CASE WHEN minute=excluded.minute THEN used+1 ELSE 1 END
            WHERE minute<>excluded.minute OR used<$limit
            """;
        sql.Parameters.AddWithValue("$owner", owner);
        sql.Parameters.AddWithValue("$kind", subscription ? "subscription" : "sync");
        sql.Parameters.AddWithValue("$limit", subscription ? 30 : 120);
        return sql.ExecuteNonQuery() == 1;
    }

    public async Task<OfflineSnapshot?> ReadAsync(string partition, string view, string key, CancellationToken cancellationToken)
    {
        if (view != "inspections" || key != "gate") return null;
        using var db = Open();
        using var command = db.CreateCommand();
        command.Parameters.AddWithValue("$owner", partition);
        command.CommandText = """
            INSERT OR IGNORE INTO notes SELECT owner,1,'Check the west gate' FROM sessions WHERE owner=$owner AND expires>unixepoch()
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
        command.CommandText = "SELECT version,body FROM notes JOIN sessions USING(owner) WHERE owner=$owner AND expires>unixepoch()";
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        var data = new JsonObject { ["text"] = reader.GetString(1) };
        using var document = JsonDocument.Parse(data.ToJsonString());
        return new(document.RootElement.Clone(), $"\"{reader.GetInt64(0)}\"");
    }

    public async Task<SyncResult> ApplyAsync(OfflineCommand command, CancellationToken cancellationToken)
    {
        if (command.View != "inspections" || command.Key != "gate") return SyncResult.Forbidden;
        if (command.Data.EnumerateObject().Count() != 1 || !command.Data.TryGetProperty("text", out var field)
            || field.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(field.GetString()) || field.GetString()!.Length > 500)
            return SyncResult.Invalid;
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var sql = db.CreateCommand();
        sql.Transaction = tx;
        sql.Parameters.AddWithValue("$id", command.OperationId.ToString());
        sql.Parameters.AddWithValue("$owner", command.Partition);
        sql.Parameters.AddWithValue("$base", command.ExpectedTag);
        sql.Parameters.AddWithValue("$text", field.GetString()!);
        sql.CommandText = "SELECT 1 FROM sessions WHERE owner=$owner AND expires>unixepoch()";
        if (await sql.ExecuteScalarAsync(cancellationToken) == null) return SyncResult.Forbidden;
        sql.CommandText = "SELECT owner=$owner AND base=$base AND body=$text FROM receipts WHERE id=$id";
        if (await sql.ExecuteScalarAsync(cancellationToken) is long match)
            return match == 1 ? SyncResult.Accepted : SyncResult.Conflict;
        sql.CommandText = """
            UPDATE notes SET version=version+1, body=$text WHERE owner=$owner AND '"' || version || '"'=$base
            """;
        if (await sql.ExecuteNonQueryAsync(cancellationToken) != 1) return SyncResult.Stale;
        sql.CommandText = "INSERT INTO receipts VALUES ($id,$owner,$base,$text,unixepoch())";
        await sql.ExecuteNonQueryAsync(cancellationToken);
        tx.Commit();
        return SyncResult.Accepted;
    }
}
