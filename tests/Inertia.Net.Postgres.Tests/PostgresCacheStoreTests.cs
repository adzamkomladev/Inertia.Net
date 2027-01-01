using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Inertia.Net.Postgres.Tests;

/// <summary>
/// The PostgreSQL cache store against a real server: set <c>POSTGRES_URL</c>; without it the tests are skipped. Each test uses a table
/// of its own.
/// </summary>
public sealed class PostgresCacheStoreTests : IAsyncDisposable
{
    private static readonly string? Url = Environment.GetEnvironmentVariable("POSTGRES_URL");
    private readonly string _table = "inertia_cache_" + Guid.NewGuid().ToString("N")[..12];
    private ServiceProvider? _app;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IInertiaCacheStore Store(Action<InertiaPostgresCacheOptions>? configure = null)
    {
        Assert.SkipWhen(Url is null, "POSTGRES_URL is not set");
        _app ??= new ServiceCollection().AddInertiaPostgresCache(o => { o.ConnectionString = Url; o.TableName = _table; configure?.Invoke(o); }).BuildServiceProvider();
        return _app.GetRequiredService<IInertiaCacheStore>();
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is null) return;
        await _app.DisposeAsync();
        await using var source = NpgsqlDataSource.Create(Url!);
        await using var drop = source.CreateCommand($"DROP TABLE IF EXISTS {_table}");
        await drop.ExecuteNonQueryAsync();
    }

    private static InertiaCacheKey Prop(string key) => new(InertiaCacheEntryKind.Prop, key);

    [Fact]
    public async Task Limited_reads_keep_slots_and_do_not_remove_a_wider_readers_value()
    {
        var store = Store(o => o.LimitPropReads = true);
        var limited = Assert.IsAssignableFrom<ILimitedPropReads>(store);
        Assert.True(limited.Enabled);
        var large = new byte[128 * 1024];
        new Random(42).NextBytes(large);
        await store.SetAsync(Prop("large"), large, Entry(), Ct);
        await store.SetAsync(Prop("small"), [7, 8], Entry(), Ct);
        var read = await limited.ReadLimitedAsync([Prop("large"), Prop("missing"), Prop("small")], [1024, 1024, 2], Ct);
        Assert.Null(read.Fence);
        Assert.Null(read.Values[0]);
        Assert.Null(read.Values[1]);
        Assert.Equal([7, 8], read.Values[2]!.Value.ToArray());
        var wider = await limited.ReadLimitedAsync([Prop("large")], [large.Length], Ct);
        Assert.Equal(large, wider.Values[0]!.Value.ToArray());
        Assert.Equal(large, await store.GetAsync(Prop("large"), Ct));
        await store.RemoveAsync(Prop("large"), Ct);
        Assert.Null((await limited.ReadLimitedAsync([Prop("large")], [large.Length], Ct)).Values[0]);
    }

    [Fact]
    public async Task Partitioned_prewarm_owner_is_fenced_after_reconnect()
    {
        var peer = Store();
        await using var partition = new StorePartition(ex => ex is NpgsqlException { IsTransient: true });
        var options = new NpgsqlConnectionStringBuilder(Url);
        var route = partition.Route(new DnsEndPoint(options.Host!, options.Port));
        options.Host = route.Address.ToString();
        options.Port = route.Port;
        await using var owner = new ServiceCollection().AddInertiaPostgresCache(o =>
        {
            o.ConnectionString = options.ConnectionString;
            o.TableName = _table;
        }).BuildServiceProvider();
        await CacheCoordinationContract.VerifyPartitionAsync(owner.GetRequiredService<IInertiaCacheStore>(), peer, partition, Ct);
    }

    [Fact]
    public async Task Shared_coordination_fences_clears_and_owner_takeover()
    {
        var first = Store();
        ServiceProvider Connect() => new ServiceCollection().AddInertiaPostgresCache(o =>
        {
            o.ConnectionString = Url;
            o.TableName = _table;
        }).BuildServiceProvider();
        await using var second = Connect();
        await CacheCoordinationContract.VerifyAsync(first, second.GetRequiredService<IInertiaCacheStore>(), Connect, Ct);
        await PrewarmHostContract.VerifyAsync(first, second.GetRequiredService<IInertiaCacheStore>(), Ct);
    }

    private static InertiaCacheKey Ssr(string key) => new(InertiaCacheEntryKind.Ssr, key);

    private static InertiaCacheEntryOptions Entry(TimeSpan? ttl = null, params string[] tags) => new(ttl ?? TimeSpan.FromMinutes(1), tags);

    [Fact]
    public void A_cap_below_one_is_rejected()
    {
        var services = new ServiceCollection().AddInertiaPostgresCache(o => { o.ConnectionString = "Host=localhost"; o.MaxSsrEntries = 0; }).BuildServiceProvider();
        Assert.Throws<Microsoft.Extensions.Options.OptionsValidationException>(() => services.GetRequiredService<IInertiaCacheStore>());
    }

    // Each query string makes its own SSR render: the sweep keeps the renders closest to expiring from piling up, and leaves props alone.
    [Fact]
    public async Task Sweep_removes_ssr_entries_past_the_cap_closest_to_expiring_first()
    {
        var store = Store(o => { o.MaxSsrEntries = 10; o.AutoRemoveExpired = false; });
        await store.SetAsync(Prop("prop"), [1], Entry(TimeSpan.FromSeconds(30)), Ct);
        for (var i = 0; i < 1023; i++)
            await store.SetAsync(Ssr("page" + i), [1], Entry(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(i)), Ct);
        // The first write and the 1,025th ask for a sweep before their own row is stored, so the 1,025th is not a render: it could be missed.
        await store.SetAsync(Prop("last"), [1], Entry(TimeSpan.FromSeconds(30)), Ct);

        await using var source = NpgsqlDataSource.Create(Url!);
        await using var count = source.CreateCommand($"SELECT count(*) FROM {_table} WHERE starts_with(key, 'inertia:ssr:')");
        var started = DateTime.UtcNow;
        while ((long)(await count.ExecuteScalarAsync(Ct))! > 10)
        {
            Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(15), "The sweep did not cap the SSR entries.");
            await Task.Delay(100, Ct);
        }

        Assert.NotNull(await store.GetAsync(Ssr("page1013"), Ct));
        Assert.Null(await store.GetAsync(Ssr("page1012"), Ct));
        Assert.NotNull(await store.GetAsync(Prop("prop"), Ct));
    }

    [Fact]
    public async Task Values_are_stored_replaced_removed_and_expire()
    {
        var store = Store();
        Assert.Equal("PostgresInertiaCacheStore", store.GetType().Name);
        Assert.Null(await store.GetAsync(Prop("a"), Ct));
        await store.SetAsync(Prop("a"), [1, 2], Entry(), Ct);
        await store.SetAsync(Prop("a"), [3], Entry(), Ct);
        Assert.Equal([3], await store.GetAsync(Prop("a"), Ct));
        await store.RemoveAsync(Prop("a"), Ct);
        Assert.Null(await store.GetAsync(Prop("a"), Ct));

        await store.SetAsync(Prop("short"), [1], Entry(TimeSpan.FromMilliseconds(50)), Ct);
        await Task.Delay(200, Ct);
        Assert.Null(await store.GetAsync(Prop("short"), Ct));
        await store.SetAsync(Prop("gone"), [1], Entry(TimeSpan.Zero), Ct);
        Assert.Null(await store.GetAsync(Prop("gone"), Ct));

        var large = new byte[3 * 1024 * 1024];
        Random.Shared.NextBytes(large);
        await store.SetAsync(Ssr("big"), large, Entry(), Ct);
        Assert.Equal(large, await store.GetAsync(Ssr("big"), Ct));
    }

    [Fact]
    public async Task Bulk_reads_return_only_present_unexpired_keys()
    {
        var store = Store();
        await store.SetAsync(Prop("a"), [1], Entry(), Ct);
        await store.SetAsync(Prop("b"), [2], Entry(), Ct);
        await using var source = NpgsqlDataSource.Create(Url!);
        await using var expired = source.CreateCommand($"UPDATE {_table} SET expires_at = now() - interval '1 minute' WHERE key = $1");
        expired.Parameters.Add(new NpgsqlParameter<string> { TypedValue = Prop("b").ToString() });
        await expired.ExecuteNonQueryAsync(Ct);

        var rows = await ((PostgresInertiaCacheStore)store).GetManyAsync([Prop("b"), Prop("missing"), Prop("a")], Ct);
        Assert.Equal(3, rows.Length);
        Assert.Null(rows[0]);
        Assert.Null(rows[1]);
        Assert.Equal([1], rows[2]!.Value.ToArray());
    }

    // A fill stores in one statement: over nothing, an expired row or a row in another format (a miss to readers), never over a live entry.
    [Fact]
    public async Task A_fill_stores_only_over_a_missing_expired_or_foreign_row()
    {
        var store = (PostgresInertiaCacheStore)Store();
        Assert.True(await store.AddAsync(Prop("a"), [1, 0], Entry(), Ct));
        Assert.False(await store.AddAsync(Prop("a"), [1, 1], Entry(), Ct));
        Assert.Equal([1, 0], await store.GetAsync(Prop("a"), Ct));

        await store.SetAsync(Prop("a"), [9], Entry(), Ct);
        Assert.True(await store.AddAsync(Prop("a"), [1, 2], Entry(), Ct));
        Assert.Equal([1, 2], await store.GetAsync(Prop("a"), Ct));

        await using var source = NpgsqlDataSource.Create(Url!);
        await using var expired = source.CreateCommand($"UPDATE {_table} SET expires_at = now() - interval '1 minute' WHERE key = $1");
        expired.Parameters.Add(new NpgsqlParameter<string> { TypedValue = Prop("a").ToString() });
        await expired.ExecuteNonQueryAsync(Ct);
        Assert.True(await store.AddAsync(Prop("a"), [1, 3], Entry(), Ct));
        Assert.Equal([1, 3], await store.GetAsync(Prop("a"), Ct));
    }

    // Writes that arrive while one is in flight share a statement: each keeps its own value, tags and fill rule.
    [Fact]
    public async Task Concurrent_writes_share_a_statement_and_each_keeps_its_value_tags_and_fill_rule()
    {
        var store = (PostgresInertiaCacheStore)Store();
        await store.SetAsync(Prop("live"), [1, 99], Entry(), Ct);
        async Task<bool> Set(int n)
        {
            await store.SetAsync(Prop("k" + n), [1, (byte)n], Entry(null, "even", "t" + n), Ct);
            return true;
        }

        var writes = Enumerable.Range(0, 64).Select(n => n % 2 == 0 ? Set(n) : store.AddAsync(Prop("k" + n), [1, (byte)n], Entry(null, "odd"), Ct).AsTask()).ToList();
        writes.Add(store.AddAsync(Prop("live"), [1, 0], Entry(), Ct).AsTask());
        writes.Add(store.AddAsync(Prop("k1"), [1, 200], Entry(), Ct).AsTask()); // a second fill of a key: the first one wins
        var results = await Task.WhenAll(writes);
        Assert.All(results[..64], Assert.True);
        Assert.False(results[64]);
        Assert.False(results[65]);
        for (var i = 0; i < 64; i++) Assert.Equal([1, (byte)i], await store.GetAsync(Prop("k" + i), Ct));
        Assert.Equal([1, 99], await store.GetAsync(Prop("live"), Ct));

        await store.RemoveByTagAsync("odd", Ct);
        Assert.Null(await store.GetAsync(Prop("k1"), Ct));
        Assert.NotNull(await store.GetAsync(Prop("k2"), Ct));
        await store.RemoveByTagAsync("t2", Ct);
        Assert.Null(await store.GetAsync(Prop("k2"), Ct));
        Assert.NotNull(await store.GetAsync(Prop("k4"), Ct));
    }

    [Fact]
    public async Task Instances_creating_the_table_at_once_do_not_fail()
    {
        Assert.SkipWhen(Url is null, "POSTGRES_URL is not set");
        var apps = Enumerable.Range(0, 6)
            .Select(_ => new ServiceCollection().AddInertiaPostgresCache(o => { o.ConnectionString = Url; o.TableName = _table; }).BuildServiceProvider())
            .ToList();
        try
        {
            // Each provider is a separate app instance with its own store and first-use table creation.
            await Task.WhenAll(apps.Select((app, i) =>
                app.GetRequiredService<IInertiaCacheStore>().SetAsync(Prop("k" + i), [1], Entry(), Ct).AsTask()));
            Assert.Equal([1], await apps[0].GetRequiredService<IInertiaCacheStore>().GetAsync(Prop("k5"), Ct));
        }
        finally
        {
            foreach (var app in apps) await app.DisposeAsync();
            _app ??= new ServiceCollection().BuildServiceProvider(); // DisposeAsync drops the table
        }
    }

    [Fact]
    public async Task A_sweep_removes_more_expired_rows_than_one_cadence_of_writes()
    {
        // The table and its backlog exist, and old1 is locked, before the store's first write (which sweeps) can run.
        Assert.SkipWhen(Url is null, "POSTGRES_URL is not set");
        await using var source = NpgsqlDataSource.Create(Url!);
        await using (var create = source.CreateCommand(InertiaPostgresCacheOptions.CreateTableSql(_table)))
            await create.ExecuteNonQueryAsync(Ct);
        await using (var backlog = source.CreateCommand(
            $"INSERT INTO {_table} (key, value, expires_at, tags) SELECT 'old' || i, '\\x01', now() - interval '1 minute', '{{}}' FROM generate_series(1, 3000) i"))
        {
            await backlog.ExecuteNonQueryAsync(Ct);
        }

        await using var connection = await source.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var locked = new NpgsqlCommand($"SELECT key FROM {_table} WHERE key = 'old1' FOR UPDATE", connection, transaction))
            await locked.ExecuteScalarAsync(Ct);
        // The triggering write completes while a row is locked; the sweep skips that row instead of waiting for it.
        await Store().SetAsync(Prop("first"), [1], Entry(), Ct).AsTask().WaitAsync(TimeSpan.FromSeconds(5), Ct);
        await using var expired = source.CreateCommand($"SELECT count(*) FROM {_table} WHERE expires_at < now()");
        for (var attempt = 0; attempt < 100 && (long)(await expired.ExecuteScalarAsync(Ct))! != 1; attempt++)
            await Task.Delay(TimeSpan.FromMilliseconds(50), Ct);
        Assert.Equal(1L, await expired.ExecuteScalarAsync(Ct)); // old1, locked during the sweep: the next one removes it
        await transaction.CommitAsync(Ct);
    }

    // An uncapped store upgraded with a large backlog: the cap deletes it a batch per transaction, sweeping again after each full batch.
    [Fact]
    public async Task An_ssr_backlog_larger_than_a_batch_is_pruned_in_batches()
    {
        Assert.SkipWhen(Url is null, "POSTGRES_URL is not set");
        await using var source = NpgsqlDataSource.Create(Url!);
        await using (var create = source.CreateCommand(InertiaPostgresCacheOptions.CreateTableSql(_table)))
            await create.ExecuteNonQueryAsync(Ct);
        await using (var backlog = source.CreateCommand(
            $"INSERT INTO {_table} (key, value, expires_at, tags) SELECT 'inertia:ssr:old' || i, '\\x01', now() + interval '1 hour', '{{}}' FROM generate_series(1, 9000) i"))
        {
            await backlog.ExecuteNonQueryAsync(Ct);
        }

        // A locked row among the victims leaves a batch short; the sweep goes on with the rest.
        await using var connection = await source.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var locked = new NpgsqlCommand($"SELECT key FROM {_table} WHERE key = 'inertia:ssr:old1' FOR UPDATE", connection, transaction))
            await locked.ExecuteScalarAsync(Ct);

        await Store(o => { o.MaxSsrEntries = 10; o.AutoRemoveExpired = false; }).SetAsync(Prop("first"), [1], Entry(), Ct);
        await using var count = source.CreateCommand($"SELECT count(*) FROM {_table} WHERE starts_with(key, 'inertia:ssr:')");
        for (var attempt = 0; attempt < 200 && (long)(await count.ExecuteScalarAsync(Ct))! > 11; attempt++)
            await Task.Delay(TimeSpan.FromMilliseconds(50), Ct);
        Assert.InRange((long)(await count.ExecuteScalarAsync(Ct))!, 10L, 11L); // 10, plus old1 if it was a victim
        await transaction.CommitAsync(Ct);
    }

    [Fact]
    public async Task Tags_and_kinds_remove_their_entries_only()
    {
        var store = Store();
        await store.SetAsync(Prop("a"), [1], Entry(null, "user:1", InertiaCacheTags.Props), Ct);
        await store.SetAsync(Prop("b"), [2], Entry(null, "user:2", InertiaCacheTags.Props), Ct);
        await store.SetAsync(Ssr("h"), [3], Entry(null, InertiaCacheTags.Ssr, "user:1"), Ct);
        await store.SetAsync(Ssr("explicit"), [4], Entry(null, InertiaCacheTags.Ssr, InertiaCacheTags.Props), Ct);
        await store.SetAsync(Prop("a"), [5], Entry(null, "user:3", InertiaCacheTags.Props), Ct); // no longer user:1

        await store.RemoveByTagAsync("user:1", Ct);
        Assert.Equal([5], await store.GetAsync(Prop("a"), Ct));
        Assert.Null(await store.GetAsync(Ssr("h"), Ct));

        await store.RemoveByTagAsync(InertiaCacheTags.Props, Ct); // every prop, and an SSR entry tagged inertia:props explicitly
        Assert.Null(await store.GetAsync(Prop("a"), Ct));
        Assert.Null(await store.GetAsync(Prop("b"), Ct));
        Assert.Null(await store.GetAsync(Ssr("explicit"), Ct));

        await store.SetAsync(Ssr("s"), [6], Entry(null, InertiaCacheTags.Ssr), Ct);
        await store.SetAsync(Prop("p"), [7], Entry(null, InertiaCacheTags.Props), Ct);
        await store.RemoveByTagAsync(InertiaCacheTags.Ssr, Ct);
        Assert.Null(await store.GetAsync(Ssr("s"), Ct));
        Assert.Equal([7], await store.GetAsync(Prop("p"), Ct));
    }

    [Fact]
    public async Task A_removal_of_another_prop_does_not_reject_a_fill_under_way()
    {
        Assert.SkipWhen(Url is null, "POSTGRES_URL is not set");
        var tables = new List<string>();
        ServiceProvider Build(bool shareRecovery)
        {
            var table = _table + "_" + tables.Count;
            tables.Add(table);
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(new Microsoft.Extensions.Hosting.Internal.HostingEnvironment
            {
                EnvironmentName = "Production", ContentRootPath = Path.GetTempPath(),
                ContentRootFileProvider = new Microsoft.Extensions.FileProviders.NullFileProvider(),
            });
            services.AddInertia(o => o.Props.ShareCacheRecovery = shareRecovery);
            services.AddInertiaPostgresCache(o => { o.ConnectionString = Url; o.TableName = table; });
            return services.BuildServiceProvider();
        }

        try
        {
            await CacheRemovalContract.VerifyAsync(Build, Ct);
        }
        finally
        {
            await using var source = NpgsqlDataSource.Create(Url!);
            foreach (var table in tables)
            {
                await using var drop = source.CreateCommand($"DROP TABLE IF EXISTS {table}");
                await drop.ExecuteNonQueryAsync(Ct);
            }
        }
    }

    [Fact]
    public async Task Cached_props_render_through_the_store_and_invalidate_by_tag()
    {
        Assert.SkipWhen(Url is null, "POSTGRES_URL is not set");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(new Microsoft.Extensions.Hosting.Internal.HostingEnvironment
        {
            EnvironmentName = "Production", ContentRootPath = Path.GetTempPath(),
            ContentRootFileProvider = new Microsoft.Extensions.FileProviders.NullFileProvider(),
        });
        services.AddInertia();
        services.AddInertiaPostgresCache(o => { o.ConnectionString = Url; o.TableName = _table; });
        _app = services.BuildServiceProvider();
        var cache = _app.GetRequiredService<IInertiaCache>();
        await cache.SetPropAsync("stats", 41, TimeSpan.FromMinutes(1), tags: ["stats"], cancellationToken: Ct);
        Assert.NotNull(await _app.GetRequiredService<IInertiaCacheStore>().GetAsync(Prop("stats"), Ct));
        await cache.RemoveByTagAsync("stats", Ct);
        Assert.Null(await _app.GetRequiredService<IInertiaCacheStore>().GetAsync(Prop("stats"), Ct));
    }

    [Fact]
    public async Task A_page_of_sixteen_missing_props_stores_them_all_and_the_next_page_loads_none()
    {
        Assert.SkipWhen(Url is null, "POSTGRES_URL is not set");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(new Microsoft.Extensions.Hosting.Internal.HostingEnvironment
        {
            EnvironmentName = "Production", ContentRootPath = Path.GetTempPath(),
            ContentRootFileProvider = new Microsoft.Extensions.FileProviders.NullFileProvider(),
        });
        services.AddInertia();
        services.AddInertiaPostgresCache(o => { o.ConnectionString = Url; o.TableName = _table; });
        _app = services.BuildServiceProvider();
        var loads = 0;
        InertiaProps Props()
        {
            var props = new InertiaProps();
            for (var i = 0; i < 16; i++)
            {
                var index = i;
                props[$"w{i}"] = Inertia.Prop(() => { Interlocked.Increment(ref loads); return index; }).Cache($"w{i}", TimeSpan.FromMinutes(1));
            }

            return props;
        }

        async Task<string> RenderAsync()
        {
            await using var scope = _app.CreateAsyncScope();
            var context = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = scope.ServiceProvider };
            context.Request.Method = "GET";
            context.Request.Path = "/";
            context.Request.Headers[InertiaHeaders.Inertia] = "true";
            context.Response.Body = new MemoryStream();
            await Inertia.Render("Test", Props()).ExecuteAsync(context);
            return System.Text.Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
        }

        Assert.Contains("\"w15\":15", await RenderAsync(), StringComparison.Ordinal);
        // A raw store read bypasses the page writer's pending fills.
        await _app.GetRequiredService<DeferredStores>().WhenIdleAsync().WaitAsync(Ct);
        for (var i = 0; i < 16; i++) Assert.NotNull(await _app.GetRequiredService<IInertiaCacheStore>().GetAsync(Prop($"w{i}"), Ct));
        Assert.Contains("\"w15\":15", await RenderAsync(), StringComparison.Ordinal);
        Assert.Equal(16, loads);
    }

    [Fact]
    public async Task The_create_table_sql_is_idempotent_and_names_its_indexes_after_the_table()
    {
        Assert.SkipWhen(Url is null, "POSTGRES_URL is not set");
        var sql = InertiaPostgresCacheOptions.CreateTableSql("public." + _table);
        Assert.Contains($"{_table}_tags_idx", sql, StringComparison.Ordinal);
        await using var source = NpgsqlDataSource.Create(Url!);
        for (var i = 0; i < 2; i++)
        {
            await using var command = source.CreateCommand(sql);
            await command.ExecuteNonQueryAsync(Ct);
        }

        Assert.Throws<ArgumentException>(() => InertiaPostgresCacheOptions.CreateTableSql("x; drop table y"));
        _app = new ServiceCollection().AddInertiaPostgresCache(o => { o.ConnectionString = Url; o.TableName = _table; o.AutoCreateTable = false; }).BuildServiceProvider();
        await Store().SetAsync(Prop("k"), [1], Entry(), Ct);
        Assert.Equal([1], await Store().GetAsync(Prop("k"), Ct));
    }
}

/// <summary>The pool the store builds from a connection string: prepared statements and no reset, unless the string says otherwise.</summary>
public sealed class PostgresCacheSourceTests
{
    [Theory]
    [InlineData("Host=localhost", 16, true)]
    [InlineData("Host=localhost;Max Auto Prepare=0", 0, true)]
    [InlineData("Host=localhost;MaxAutoPrepare=4", 4, true)]
    [InlineData("Host=localhost;No Reset On Close=false", 16, false)]
    public async Task The_owned_pool_prepares_statements_unless_the_connection_string_opts_out(string connectionString, int prepared, bool noReset)
    {
        await using var source = PostgresInertiaCacheStore.OwnedSource(connectionString);
        var settings = new NpgsqlConnectionStringBuilder(source.ConnectionString);
        Assert.Equal(prepared, settings.MaxAutoPrepare);
        Assert.Equal(noReset, settings.NoResetOnClose);
    }
}
