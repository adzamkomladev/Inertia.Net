using Inertia.Net.Pwa;

// One delivery worker per sample database. The inbox and its jobs commit together.
internal sealed class InboxDelivery(IServiceScopeFactory factory, IPushSubscriptionStore devices) : BackgroundService
{
    internal static async Task<int> EnqueueAsync(string owner, IPushSubscriptionStore store, bool delayed, CancellationToken token)
    {
        var id = Guid.NewGuid().ToString();
        using var db = FieldStore.Open();
        using var tx = db.BeginTransaction();
        using var sql = db.CreateCommand();
        sql.Transaction = tx;
        sql.Parameters.AddWithValue("$id", id);
        sql.Parameters.AddWithValue("$owner", owner);
        sql.CommandText = "INSERT INTO inbox VALUES ($id,$owner,unixepoch())";
        await sql.ExecuteNonQueryAsync(token);
        var jobs = 0;
        sql.Parameters.AddWithValue("$delay", delayed ? 30 : 0);
        foreach (var installation in DeviceStore.Installations(owner))
        {
            if (await store.FindAsync(owner, installation, token) is not { Device.Enabled: true } device) continue;
            sql.Parameters.AddWithValue("$device", installation.ToString());
            sql.Parameters.AddWithValue("$registration", device.Registration.ToString());
            sql.CommandText = """
                INSERT INTO jobs(id,owner,device,registration,expires,due)
                VALUES ($id,$owner,$device,$registration,unixepoch()+300,unixepoch()+$delay)
                """;
            jobs += await sql.ExecuteNonQueryAsync(token);
            sql.Parameters.RemoveAt("$device");
            sql.Parameters.RemoveAt("$registration");
        }
        tx.Commit();
        return jobs;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            using var db = FieldStore.Open();
            using var sql = db.CreateCommand();
            sql.CommandText = """
                SELECT id,owner,device,registration,expires,attempts,
                    (SELECT COUNT(*) FROM inbox WHERE owner=jobs.owner)
                FROM jobs WHERE due<=unixepoch() LIMIT 1
                """;
            using var row = await sql.ExecuteReaderAsync(stoppingToken);
            if (!await row.ReadAsync(stoppingToken)) continue;
            var id = row.GetString(0);
            var owner = row.GetString(1);
            var device = row.GetString(2);
            var registration = row.GetString(3);
            var expires = DateTimeOffset.FromUnixTimeSeconds(row.GetInt64(4));
            var attempts = row.GetInt32(5);
            var unread = row.GetInt32(6);
            row.Close();
            var retry = 0;
            if (expires > DateTimeOffset.UtcNow && await devices.FindAsync(owner, Guid.Parse(device), stoppingToken) is { } current
                && current.Registration.ToString() == registration)
            {
                using var scope = factory.CreateScope();
                var result = await scope.ServiceProvider.GetRequiredService<IInboxPushSender>()
                    .SendAsync(current, Guid.Parse(id), unread, expires, stoppingToken);
                if (result.Transient && attempts < 4)
                    retry = (int)Math.Clamp(Math.Ceiling(result.RetryAfter?.TotalSeconds ?? (5 << attempts)), 1, 3600);
            }
            sql.CommandText = retry > 0
                ? "UPDATE jobs SET attempts=attempts+1,due=unixepoch()+$retry WHERE id=$id AND device=$device"
                : "DELETE FROM jobs WHERE id=$id AND device=$device";
            sql.Parameters.AddWithValue("$retry", retry);
            sql.Parameters.AddWithValue("$device", device);
            sql.Parameters.AddWithValue("$id", id);
            await sql.ExecuteNonQueryAsync(stoppingToken);
        }
    }
}
