using System.Transactions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Inertia.Net.EntityFrameworkCore.Tests;

public sealed class LiveEventTests : IAsyncLifetime
{
    private sealed class Order
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    private sealed class Orders(DbContextOptions<Orders> options) : DbContext(options)
    {
        public DbSet<Order> Rows => Set<Order>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Order>().HasIndex(o => o.Name).IsUnique();
    }

    private sealed class Recorder : IInertiaLive
    {
        public List<string> Sent { get; } = [];
        public Func<Task>? OnPublish { get; set; }

        public async ValueTask PublishAsync(LiveEvent @event, string? exceptSocketId = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (OnPublish is { } publish) await publish();
            Sent.Add(@event.Channel.Name);
        }

        public ValueTask PublishAsync<TProps>(LiveEvent @event, TProps props, string? exceptSocketId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask PublishAsync<TProps>(LiveEvent @event, TProps props, System.Text.Json.Serialization.Metadata.JsonTypeInfo<TProps> jsonTypeInfo, string? exceptSocketId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private readonly string _path = Path.Join(Path.GetTempPath(), $"inertia-live-{Guid.NewGuid():N}.db");
    private readonly Recorder _live = new();
    private Orders _db = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Orders Open() => new((DbContextOptions<Orders>)new DbContextOptionsBuilder<Orders>().UseSqlite($"Data Source={_path};Pooling=False")
        .ConfigureWarnings(w => w.Ignore(RelationalEventId.AmbientTransactionWarning))
        .PublishLiveEvents(_live, map => map
            .On<Order>(o => new LiveEvent("OrderUpdated", LiveChannel.Private($"orders.{o.Id}")))
            .On<Order>((_, state) => state == EntityState.Modified ? [] : [new LiveEvent("OrdersChanged", LiveChannel.Private("orders"))])).Options);

    public async ValueTask InitializeAsync()
    {
        _db = Open();
        await _db.Database.EnsureCreatedAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _db.DisposeAsync();
        File.Delete(_path);
    }

    private string[] Taken()
    {
        string[] sent = [.. _live.Sent.Order(StringComparer.Ordinal)];
        _live.Sent.Clear();
        return sent;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_save_publishes_each_event_once_with_generated_keys_after_the_data_is_visible(bool sync)
    {
        Task<int> Save() => sync ? Task.FromResult(_db.SaveChanges()) : _db.SaveChangesAsync(Ct);
        var visible = 0;
        _live.OnPublish = async () =>
        {
            await using var other = Open();
            visible = await other.Rows.CountAsync(Ct);
        };
        var (first, second) = (new Order { Name = "a" }, new Order { Name = "b" });
        _db.AddRange(first, second);
        await Save();
        Assert.Equal(["orders", $"orders.{first.Id}", $"orders.{second.Id}"], Taken());
        Assert.Equal(2, visible);

        first.Name = "c";
        await Save();
        Assert.Equal([$"orders.{first.Id}"], Taken());
        await Save(); // nothing changed
        Assert.Empty(Taken());

        _db.Remove(second);
        await Save();
        Assert.Equal(["orders", $"orders.{second.Id}"], Taken());
        Assert.Equal(1, visible);
    }

    [Fact]
    public async Task A_transaction_publishes_on_commit_and_not_after_a_rollback_or_a_failed_save()
    {
        await using (await _db.Database.BeginTransactionAsync(Ct))
        {
            _db.Add(new Order { Name = "rolled back" });
            await _db.SaveChangesAsync(Ct);
            Assert.Empty(Taken());
        } // disposed without a commit

        _db.ChangeTracker.Clear();
        await using (var rollback = await _db.Database.BeginTransactionAsync(Ct))
        {
            _db.Add(new Order { Name = "rolled back" });
            await _db.SaveChangesAsync(Ct);
            await rollback.RollbackAsync(Ct);
        }

        _db.ChangeTracker.Clear();
        Order one, two;
        await using (var commit = await _db.Database.BeginTransactionAsync(Ct))
        {
            _db.Add(one = new Order { Name = "one" });
            await _db.SaveChangesAsync(Ct);
            _db.Add(two = new Order { Name = "two" });
            await _db.SaveChangesAsync(Ct);
            Assert.Empty(Taken());
            await commit.CommitAsync(Ct);
        }

        Assert.Equal(["orders", $"orders.{one.Id}", $"orders.{two.Id}"], Taken());

        var duplicate = _db.Add(new Order { Name = "one" });
        await Assert.ThrowsAsync<DbUpdateException>(() => _db.SaveChangesAsync(Ct));
        Assert.Empty(Taken());
        duplicate.State = EntityState.Detached;
        two.Name = "three";
        await _db.SaveChangesAsync(Ct);
        Assert.Equal([$"orders.{two.Id}"], Taken());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_ambient_transaction_publishes_when_it_completes(bool complete)
    {
        using (var scope = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled))
        {
            _db.Add(new Order { Name = "ambient" });
            await _db.SaveChangesAsync(Ct);
            Assert.Empty(Taken());
            if (complete) scope.Complete();
        }

        Assert.Equal(complete ? 2 : 0, Taken().Length);
    }

    [Fact]
    public async Task A_failed_publish_does_not_fail_the_save()
    {
        _live.OnPublish = () => throw new IOException("the backplane is down");
        _db.Add(new Order { Name = "saved" });
        Assert.Equal(1, await _db.SaveChangesAsync(Ct));
        Assert.Equal(1, await _db.Rows.CountAsync(Ct));
    }
}
