using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Inertia.Net;

/// <summary>Which live events a save publishes; see <see cref="InertiaLiveEventExtensions.PublishLiveEvents"/>.</summary>
public sealed class LiveEventMap
{
    internal List<Func<object, EntityState, IEnumerable<LiveEvent>>> Rules { get; } = [];

    /// <summary>Publishes <paramref name="event"/> for each <typeparamref name="TEntity"/> (or a type derived from it) added, changed or deleted.</summary>
    public LiveEventMap On<TEntity>(Func<TEntity, LiveEvent> @event) where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(@event);
        return On<TEntity>((entity, _) => [@event(entity)]);
    }

    /// <summary>
    /// Publishes the events returned for each <typeparamref name="TEntity"/> and what happened to it (<see cref="EntityState.Added"/>,
    /// <see cref="EntityState.Modified"/> or <see cref="EntityState.Deleted"/>). Called once the save has succeeded, so generated keys are set.
    /// </summary>
    public LiveEventMap On<TEntity>(Func<TEntity, EntityState, IEnumerable<LiveEvent>> events) where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(events);
        Rules.Add((entity, state) => entity is TEntity match ? events(match, state) : []);
        return this;
    }
}

/// <summary>Publishes live events when Entity Framework Core saves.</summary>
public static class InertiaLiveEventExtensions
{
    /// <summary>
    /// Publishes live events for the entities <c>SaveChanges</c> writes, so every page showing them reloads its live props:
    /// <c>options.UseNpgsql(...).PublishLiveEvents(live, map =&gt; map.On&lt;Order&gt;(o =&gt; Events.OrderUpdated(o.Id)))</c>. An event is sent
    /// without values, once per save or transaction, and only after the commit. <c>ExecuteUpdate</c>, <c>ExecuteDelete</c>, raw SQL and a
    /// transaction that is committed without Entity Framework (<c>UseTransaction</c>) publish nothing: publish for those yourself. A failed
    /// publish is logged; the save has already succeeded.
    /// </summary>
    /// <param name="builder">The context's options.</param>
    /// <param name="live">The publisher, <c>sp.GetRequiredService&lt;IInertiaLive&gt;()</c> in <c>AddDbContext((sp, options) =&gt; ...)</c>.</param>
    /// <param name="configure">Maps entities to events.</param>
    public static DbContextOptionsBuilder PublishLiveEvents(this DbContextOptionsBuilder builder, IInertiaLive live, Action<LiveEventMap> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(live);
        ArgumentNullException.ThrowIfNull(configure);
        var map = new LiveEventMap();
        configure(map);
        return builder.AddInterceptors(new LiveEventInterceptor(live, [.. map.Rules]));
    }
}

internal sealed partial class LiveEventInterceptor(IInertiaLive live, Func<object, EntityState, IEnumerable<LiveEvent>>[] rules)
    : ISaveChangesInterceptor, IDbTransactionInterceptor
{
    private sealed class Pending
    {
        public List<(object Entity, EntityState State)> Saving { get; } = [];
        public HashSet<LiveEvent> Committing { get; } = [];
        public object? Transaction { get; set; } // the EF transaction's id, or the ambient transaction, that Committing belongs to
    }

    private readonly ConditionalWeakTable<DbContext, Pending> _pending = [];

    private void Saving(DbContext? context)
    {
        if (context is null) return;
        var saving = _pending.GetOrCreateValue(context).Saving;
        saving.Clear(); // of a save that failed before it was reported
        foreach (var entry in context.ChangeTracker.Entries())
            if (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted) saving.Add((entry.Entity, entry.State));
    }

    // The events to publish now; those inside a transaction wait for its commit.
    private HashSet<LiveEvent> Saved(DbContext? context)
    {
        if (context is null || !_pending.TryGetValue(context, out var pending) || pending.Saving.Count == 0) return [];
        var events = new HashSet<LiveEvent>();
        foreach (var (entity, state) in pending.Saving)
            foreach (var rule in rules) events.UnionWith(rule(entity, state));
        pending.Saving.Clear();
        if (events.Count == 0) return events;

        var ambient = context.Database.GetEnlistedTransaction() ?? Transaction.Current;
        object? transaction = context.Database.CurrentTransaction?.TransactionId ?? (object?)ambient;
        if (transaction is null) return events;
        if (!transaction.Equals(pending.Transaction))
        {
            pending.Committing.Clear(); // of a transaction that was dropped without a rollback
            pending.Transaction = transaction;
            if (transaction is Transaction)
            {
                ambient!.TransactionCompleted += (_, e) =>
                {
                    HashSet<LiveEvent> committed;
                    lock (pending)
                    {
                        committed = [.. pending.Committing];
                        pending.Committing.Clear();
                        pending.Transaction = null;
                    }

                    if (e.Transaction?.TransactionInformation.Status == TransactionStatus.Committed) _ = PublishAsync(context, committed);
                };
            }
        }

        lock (pending) pending.Committing.UnionWith(events);
        return [];
    }

    private HashSet<LiveEvent> Committed(TransactionEventData data)
    {
        if (data.Context is null || !_pending.TryGetValue(data.Context, out var pending) || !data.TransactionId.Equals(pending.Transaction)) return [];
        HashSet<LiveEvent> events = [.. pending.Committing];
        pending.Committing.Clear();
        pending.Transaction = null;
        return events;
    }

    private void Dropped(TransactionEventData data) => _ = Committed(data);

    private void Failed(DbContext? context)
    {
        if (context is not null && _pending.TryGetValue(context, out var pending)) pending.Saving.Clear();
    }

    // The data is committed: neither a cancelled request nor a publish that fails may look like a failed save.
    private async Task PublishAsync(DbContext? context, HashSet<LiveEvent> events)
    {
        foreach (var @event in events)
        {
            try
            {
                await live.PublishAsync(@event, cancellationToken: CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                try
                {
                    if (context?.GetService<ILoggerFactory>().CreateLogger("Inertia.Net.Live") is { } logger)
                        LogPublishFailed(logger, exception, @event.Name, @event.Channel.Key);
                }
                catch (ObjectDisposedException)
                {
                    // An ambient transaction completed after its context was disposed.
                }
            }
        }
    }

    public InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Saving(eventData.Context);
        return result;
    }

    public ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Saving(eventData.Context);
        return new(result);
    }

    public int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        PublishAsync(eventData.Context, Saved(eventData.Context)).GetAwaiter().GetResult();
        return result;
    }

    public async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        await PublishAsync(eventData.Context, Saved(eventData.Context)).ConfigureAwait(false);
        return result;
    }

    public void SaveChangesFailed(DbContextErrorEventData eventData) => Failed(eventData.Context);

    public Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Failed(eventData.Context);
        return Task.CompletedTask;
    }

    public void SaveChangesCanceled(DbContextEventData eventData) => Failed(eventData.Context);

    public Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default)
    {
        Failed(eventData.Context);
        return Task.CompletedTask;
    }

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) =>
        PublishAsync(eventData.Context, Committed(eventData)).GetAwaiter().GetResult();

    public Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default) =>
        PublishAsync(eventData.Context, Committed(eventData));

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => Dropped(eventData);

    public Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Dropped(eventData);
        return Task.CompletedTask;
    }

    [LoggerMessage(1, LogLevel.Error, "Publishing live event {Event} on {Channel} after a save failed; clients showing the old value keep it until they reload.")]
    private static partial void LogPublishFailed(ILogger logger, Exception exception, string @event, string channel);
}
