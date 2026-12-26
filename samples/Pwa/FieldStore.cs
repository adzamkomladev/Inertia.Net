using System.Text.Json;
using System.Text.Json.Nodes;
using Inertia.Net.Pwa;
using Microsoft.Data.Sqlite;

internal sealed class FieldStore : IOfflineStore, IOfflineCommandStore
{
    internal static SqliteConnection Open()
    {
        var db = new SqliteConnection("Data Source=inspections.db");
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS notes(owner TEXT PRIMARY KEY, version INTEGER, body TEXT);
            CREATE TABLE IF NOT EXISTS receipts(id TEXT PRIMARY KEY, owner TEXT, base TEXT, body TEXT, created INTEGER);
            CREATE TABLE IF NOT EXISTS inbox(id TEXT PRIMARY KEY, owner TEXT, created INTEGER);
            CREATE TABLE IF NOT EXISTS jobs(id TEXT, owner TEXT, device TEXT, registration TEXT, expires INTEGER,
                attempts INTEGER DEFAULT 0, due INTEGER DEFAULT 0, PRIMARY KEY(id, device));
            """;
        command.ExecuteNonQuery();
        return db;
    }

    public async Task<OfflineSnapshot?> ReadAsync(string partition, string view, string key, CancellationToken cancellationToken)
    {
        if (view != "inspections" || key != "gate") return null;
        using var db = Open();
        using var command = db.CreateCommand();
        command.Parameters.AddWithValue("$owner", partition);
        command.CommandText = "INSERT OR IGNORE INTO notes VALUES ($owner,1,'Check the west gate')";
        await command.ExecuteNonQueryAsync(cancellationToken);
        command.CommandText = "SELECT version,body FROM notes WHERE owner=$owner";
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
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
