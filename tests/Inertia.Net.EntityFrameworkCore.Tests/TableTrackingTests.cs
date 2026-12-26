using System.Text.Json.Nodes;
using System.Transactions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using static Inertia.Net.Inertia;

namespace Inertia.Net.EntityFrameworkCore.Tests;

public sealed class TableTrackingTests : IAsyncLifetime
{
    private sealed class Order
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    private sealed class Customer
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    private sealed class Shop(DbContextOptions<Shop> options) : DbContext(options)
    {
        public DbSet<Order> Orders => Set<Order>();
        public DbSet<Customer> Customers => Set<Customer>();
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Customer>().HasIndex(c => c.Name).IsUnique();
    }

    private sealed class Warnings : ILoggerProvider, ILogger
    {
        public List<string> Messages { get; } = [];
        public ILogger CreateLogger(string categoryName) => this;
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) lock (Messages) Messages.Add(formatter(state, exception));
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _path = Path.Join(Path.GetTempPath(), $"inertia-tables-{Guid.NewGuid():N}.db");
    private readonly Warnings _warnings = new();
    private ServiceProvider _services = null!;
    private int _loads;

    public async ValueTask InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(_warnings));
        services.AddSingleton<IHostEnvironment>(new HostEnvironment());
        services.AddInertia();
        services.AddDbContext<Shop>((sp, options) => options.UseSqlite($"Data Source={_path};Pooling=False")
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.AmbientTransactionWarning))
            .TrackCachedTables(sp.GetRequiredService<IInertiaCache>()));
        _services = services.BuildServiceProvider();
        await using var scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<Shop>().Database.EnsureCreatedAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        File.Delete(_path);
    }

    private sealed class HostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

    private async Task<JsonNode?> LoadAsync(Func<InertiaProp> prop)
    {
        await using var scope = _services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Headers[InertiaHeaders.Inertia] = "true";
        context.Response.Body = new MemoryStream();
        await Render("Orders", new InertiaProps { ["value"] = prop() }).ExecuteAsync(context);
        return JsonNode.Parse(((MemoryStream)context.Response.Body).ToArray())!["props"]!["value"];
    }

    private Task<JsonNode?> CountAsync(string key) => LoadAsync(() => Prop<Shop, int>((db, ct) =>
    {
        Interlocked.Increment(ref _loads);
        return db.Orders.CountAsync(ct);
    }).Cache(key, TimeSpan.FromMinutes(5)).TrackTables());

    private async Task WriteAsync(Func<Shop, Task> write)
    {
        await using var scope = _services.CreateAsyncScope();
        await write(scope.ServiceProvider.GetRequiredService<Shop>());
    }

    // Loads until the value is cached, then forgets the count.
    private async Task WarmAsync(string key)
    {
        await CountAsync(key);
        await CountAsync(key);
        _loads = 0;
        await CountAsync(key);
        Assert.Equal(0, _loads);
    }

    [Theory]
    [InlineData("save")]
    [InlineData("save-sync")]
    [InlineData("update")]
    [InlineData("delete")]
    [InlineData("sql")]
    [InlineData("longSql")]
    [InlineData("returning")]
    [InlineData("transaction")]
    [InlineData("ambient")]
    public async Task A_write_removes_the_values_that_read_the_table(string kind)
    {
        await WriteAsync(async db => { db.Add(new Order { Name = "first" }); await db.SaveChangesAsync(Ct); });
        await WarmAsync(kind);

        await WriteAsync(async db =>
        {
            switch (kind)
            {
                case "save": db.Add(new Order()); await db.SaveChangesAsync(Ct); break;
                case "save-sync": db.Add(new Order()); db.SaveChanges(); break;
                case "update": await db.Orders.ExecuteUpdateAsync(s => s.SetProperty(o => o.Name, "x"), Ct); break;
                case "delete": await db.Orders.ExecuteDeleteAsync(Ct); break;
                case "longSql":
                    await db.Database.ExecuteSqlRawAsync("""UPDATE "Orders" SET "Name" = 'y'""".PadRight(5000), Ct);
                    break;
                case "sql": await db.Database.ExecuteSqlRawAsync("""UPDATE "Orders" SET "Name" = 'y'""", Ct); break;
                case "returning": await db.Orders.FromSqlRaw("""UPDATE "Orders" SET "Name" = 'z' RETURNING *""").AsNoTracking().ToListAsync(Ct); break;
                case "transaction":
                    await using (var transaction = await db.Database.BeginTransactionAsync(Ct))
                    {
                        db.Add(new Order());
                        await db.SaveChangesAsync(Ct);
                        await transaction.CommitAsync(Ct);
                    }

                    break;
                case "ambient":
                    using (var scope = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled))
                    {
                        db.Add(new Order());
                        await db.SaveChangesAsync(Ct);
                        scope.Complete();
                    }

                    break;
            }
        });
        var expected = kind switch { "delete" => 0, "update" or "sql" or "longSql" or "returning" => 1, _ => 2 };
        Assert.Equal(expected, (int?)await CountAsync(kind));
        Assert.Equal(1, _loads);
    }

    [Fact]
    public async Task Other_tables_reads_and_rollbacks_remove_nothing_and_commits_wait()
    {
        await WarmAsync("kept");
        await WriteAsync(async db =>
        {
            db.Add(new Customer { Name = "Ada" });
            await db.SaveChangesAsync(Ct);
            await db.Orders.ToListAsync(Ct);
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            db.Add(new Order());
            await db.SaveChangesAsync(Ct);
            Assert.Equal(0, _loads);
            await transaction.RollbackAsync(Ct);
            db.ChangeTracker.Clear();
            db.Add(new Customer { Name = "Grace" }); // a later write does not remove what was rolled back
            await db.SaveChangesAsync(Ct);
        });
        Assert.Equal(0, (int?)await CountAsync("kept"));
        Assert.Equal(0, _loads);
    }

    [Fact]
    public async Task A_loader_that_turns_to_another_table_is_not_stored_until_that_table_is_known()
    {
        var customers = false;
        var loads = 0;
        Task<JsonNode?> Load(string key) => LoadAsync(() => Prop<Shop, int>((db, ct) =>
        {
            loads++;
            return customers ? db.Customers.CountAsync(ct) : db.Orders.CountAsync(ct);
        }).Cache(key, TimeSpan.FromMinutes(5)).TrackTables());

        await Load("a"); // learns Orders
        await Load("a"); // stored
        await Load("a");
        Assert.Equal(2, loads);
        customers = true;
        await Load("b"); // reads Customers, unknown when it started: not stored
        await Load("b");
        await Load("b");
        Assert.Equal(4, loads);
        await WriteAsync(async db => { db.Add(new Customer { Name = "Ada" }); await db.SaveChangesAsync(Ct); });
        Assert.Equal(1, (int?)await Load("b"));
    }

    [Fact]
    public async Task Concurrent_first_loads_all_get_a_value()
    {
        var values = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => CountAsync("busy")));
        Assert.All(values, v => Assert.Equal(0, (int?)v));
    }

    [Fact]
    public async Task A_loader_without_tracked_tables_is_not_cached_and_warns_once()
    {
        var loads = 0;
        Task<JsonNode?> Load() => LoadAsync(() => Prop(() => ++loads).Cache("none", TimeSpan.FromMinutes(5)).TrackTables());
        await Load();
        Assert.Equal(2, (int?)await Load());
        Assert.Single(_warnings.Messages, m => m.Contains("tracks tables", StringComparison.Ordinal));
        Assert.Throws<InvalidOperationException>(() => Prop(() => 1).TrackTables());
    }
}
