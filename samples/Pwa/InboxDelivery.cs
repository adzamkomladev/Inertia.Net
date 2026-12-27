using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Inertia.Net.Pwa;

// One delivery worker per sample database. The inbox and its jobs commit together.
internal sealed class InboxDelivery(IServiceScopeFactory factory, IPushSubscriptionStore devices) : BackgroundService
{
    private const int MaxJobs = 100;
    private const int DailyAttempts = 1000;
    private const int MaxAttempts = 5;

    internal static async Task<int?> EnqueueAsync(string owner, IPushSubscriptionStore store, bool delayed, CancellationToken token,
        string database = FieldStore.Database)
    {
        var id = Guid.NewGuid().ToString();
        using var db = FieldStore.Open(database);
        using var tx = db.BeginTransaction();
        using var sql = db.CreateCommand();
        sql.Transaction = tx;
        sql.Parameters.AddWithValue("$id", id);
        sql.Parameters.AddWithValue("$owner", owner);
        sql.CommandText = "DELETE FROM jobs WHERE expires<=unixepoch()";
        await sql.ExecuteNonQueryAsync(token);
        sql.CommandText = """
            INSERT INTO inbox SELECT $id,$owner,unixepoch() FROM sessions WHERE owner=$owner AND expires>unixepoch()
              AND (SELECT COUNT(*) FROM inbox WHERE owner=$owner AND created>unixepoch()-60)<10
              AND NOT EXISTS (SELECT 1 FROM delivery_budget WHERE day=unixepoch()/86400 AND attempts>=$daily)
            """;
        sql.Parameters.AddWithValue("$daily", DailyAttempts);
        if (await sql.ExecuteNonQueryAsync(token) != 1) return null;
        sql.CommandText = "SELECT COUNT(*) FROM jobs";
        var queued = (long)(await sql.ExecuteScalarAsync(token))!;
        var alerts = 0;
        sql.Parameters.AddWithValue("$lifetime", 300);
        sql.Parameters.AddWithValue("$delay", delayed ? 30 : 0);
        foreach (var installation in DeviceStore.Installations(owner, database))
        {
            if (await store.FindAsync(owner, installation, token) is not { Device.Enabled: true } device) continue;
            sql.Parameters.AddWithValue("$device", installation.ToString());
            sql.Parameters.AddWithValue("$registration", device.Registration.ToString());
            // Keep the first immediate alert's deadline. A delayed or claimed job has a different due time.
            // The worker counts every inbox row when it claims the alert.
            sql.CommandText = """
                SELECT 1 FROM jobs WHERE owner=$owner AND device=$device AND registration=$registration
                  AND attempts=0 AND due=expires-$lifetime AND expires>unixepoch() LIMIT 1
                """;
            if (delayed || await sql.ExecuteScalarAsync(token) == null)
            {
                if (queued >= MaxJobs) return null; // roll back the entire event
                sql.CommandText = """
                    INSERT INTO jobs(id,owner,device,registration,expires,due)
                    VALUES ($id,$owner,$device,$registration,unixepoch()+$lifetime,unixepoch()+$delay)
                    """;
                queued += await sql.ExecuteNonQueryAsync(token);
            }
            alerts++;
            sql.Parameters.RemoveAt("$device");
            sql.Parameters.RemoveAt("$registration");
        }
        tx.Commit();
        return alerts;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        while (await timer.WaitForNextTickAsync(stoppingToken))
            await DispatchAsync(FieldStore.Database, stoppingToken);
    }

    internal async Task DispatchAsync(string database, CancellationToken stoppingToken)
    {
        using var db = FieldStore.Open(database);
        using var claim = db.BeginTransaction();
        using var sql = db.CreateCommand();
        sql.Transaction = claim;
        sql.CommandText = """
            SELECT id,owner,device,registration,expires,attempts,
                (SELECT COUNT(*) FROM inbox WHERE owner=jobs.owner)
            FROM jobs WHERE due<=unixepoch() AND expires>unixepoch() AND attempts<$max
            ORDER BY due LIMIT 1
            """;
        sql.Parameters.AddWithValue("$max", MaxAttempts);
        using var row = await sql.ExecuteReaderAsync(stoppingToken);
        if (!await row.ReadAsync(stoppingToken)) return;
        var id = row.GetString(0);
        var owner = row.GetString(1);
        var device = row.GetString(2);
        var registration = row.GetString(3);
        var expires = DateTimeOffset.FromUnixTimeSeconds(row.GetInt64(4));
        var attempts = row.GetInt32(5);
        var unread = row.GetInt32(6);
        row.Close();
        // Count every attempt, including retries. Reserve before network I/O so a restart cannot reset the budget.
        sql.CommandText = """
            INSERT INTO delivery_budget VALUES (unixepoch()/86400,1)
            ON CONFLICT(day) DO UPDATE SET attempts=attempts+1 WHERE attempts<$daily
            """;
        sql.Parameters.AddWithValue("$daily", DailyAttempts);
        if (await sql.ExecuteNonQueryAsync(stoppingToken) != 1) return;
        sql.Parameters.AddWithValue("$device", device);
        sql.Parameters.AddWithValue("$id", id);
        sql.Parameters.AddWithValue("$attempt", attempts + 1);
        sql.CommandText = "UPDATE jobs SET attempts=$attempt,due=unixepoch()+60 WHERE id=$id AND device=$device";
        await sql.ExecuteNonQueryAsync(stoppingToken);
        claim.Commit();
        sql.Transaction = null;
        var retry = 0;
        if (expires > DateTimeOffset.UtcNow && await devices.FindAsync(owner, Guid.Parse(device), stoppingToken) is { } current
            && current.Registration.ToString() == registration)
        {
            using var scope = factory.CreateScope();
            var result = await scope.ServiceProvider.GetRequiredService<IInboxPushSender>()
                .SendAsync(current, Guid.Parse(id), unread, expires, stoppingToken);
            if (result.Transient && attempts + 1 < MaxAttempts)
                retry = (int)Math.Clamp(Math.Ceiling(result.RetryAfter?.TotalSeconds ?? (5 << attempts)), 1, 3600);
        }
        sql.CommandText = retry > 0
            ? "UPDATE jobs SET due=unixepoch()+$retry WHERE id=$id AND device=$device AND attempts=$attempt"
            : "DELETE FROM jobs WHERE id=$id AND device=$device AND attempts=$attempt";
        sql.Parameters.AddWithValue("$retry", retry);
        await sql.ExecuteNonQueryAsync(stoppingToken);
    }
}
