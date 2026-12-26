using System.Collections.Concurrent;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Logging;

namespace Inertia.Net;

/// <summary>Cached props that are removed when a table their loader reads changes.</summary>
public static class InertiaTableTrackingExtensions
{
    /// <summary>
    /// Removes the cached value when Entity Framework Core writes to a table the loader reads:
    /// <c>Prop&lt;AppDb, OrderList&gt;(LoadOrders).Cache("orders", TimeSpan.FromMinutes(5)).TrackTables()</c>. The contexts need
    /// <see cref="TrackCachedTables"/>. The tables are learned as the loader runs, so the first load in each app instance is not stored. Any write to a
    /// table removes every value that reads it. Changes Entity Framework Core does not see (another application, a trigger, a stored
    /// procedure, a table behind a view, a table outside the model) remove nothing: the cache duration remains the limit for those, or remove
    /// <see cref="InertiaCacheTags.Table"/> yourself. Call after <c>Cache()</c>.
    /// </summary>
    /// <param name="prop">The cached prop.</param>
    /// <param name="file">Set by the compiler: with <paramref name="line"/>, the call whose loads share what they learned.</param>
    /// <param name="line">Set by the compiler.</param>
    /// <exception cref="InvalidOperationException">The prop is not cached.</exception>
    public static InertiaProp TrackTables(this InertiaProp prop, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        ArgumentNullException.ThrowIfNull(prop);
        if (prop.Caching is null) throw new InvalidOperationException("TrackTables() applies to cached props: call Cache() first.");
        prop.Tables = Sites.GetOrAdd((file, line), static _ => new TableReads());
        return prop;
    }

    // One per call in the app's code, so bounded by it, whatever the cache keys are.
    private static readonly ConcurrentDictionary<(string File, int Line), TableReads> Sites = new();

    /// <summary>
    /// Lets cached props follow the tables of this context (<see cref="TrackTables"/>): notes the tables their loaders query, and after a write
    /// removes the values that read them, once it is committed. Covers <c>SaveChanges</c>, <c>ExecuteUpdate</c>, <c>ExecuteDelete</c> and raw SQL that names a
    /// table of the model. A transaction committed without Entity Framework Core (<c>UseTransaction</c>) removes nothing. A cache that fails is
    /// logged; the write has already succeeded.
    /// </summary>
    /// <param name="builder">The context's options.</param>
    /// <param name="cache">The cache, <c>sp.GetRequiredService&lt;IInertiaCache&gt;()</c> in <c>AddDbContext((sp, options) =&gt; ...)</c>.</param>
    public static DbContextOptionsBuilder TrackCachedTables(this DbContextOptionsBuilder builder, IInertiaCache cache)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(cache);
        return builder.AddInterceptors(new TableInterceptor(cache));
    }
}

internal sealed partial class TableInterceptor(IInertiaCache cache) : DbCommandInterceptor, ISaveChangesInterceptor, IDbTransactionInterceptor
{
    private const int MaxCommands = 1024; // per model; SQL with values written into it could otherwise grow without end

    private sealed class ModelTables(IModel model)
    {
        private readonly (string Name, string Tag)[] _tables = [.. model.GetRelationalModel().Tables.Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => (name, InertiaCacheTags.Table(name)))];
        private readonly Lock _admission = new();
        private readonly ConcurrentDictionary<string, string[]> _commands = new(StringComparer.Ordinal);

        /// <summary>The tags of the tables named in <paramref name="sql"/>; one named in a literal or a comment counts too, which only removes more.</summary>
        public string[] Tags(string sql, CommandSource source)
        {
            // Retain short, reusable templates only. Never skip detection on uncached commands.
            var reusable = source is CommandSource.LinqQuery or CommandSource.SaveChanges
                && sql.Length <= 4096 && !sql.Contains('\'') && !sql.Contains("--", StringComparison.Ordinal)
                && !sql.Contains("/*", StringComparison.Ordinal);
            if (reusable && _commands.TryGetValue(sql, out var tags)) return tags;
            tags = [.. _tables.Where(t => HasWord(sql, t.Name)).Select(t => t.Tag)];
            if (reusable)
            {
                lock (_admission)
                {
                    if (_commands.Count < MaxCommands) _commands.TryAdd(sql, tags);
                }
            }
            return tags;
        }
    }

    private sealed class Pending
    {
        public HashSet<string> Tags { get; } = new(StringComparer.Ordinal); // written, not removed yet; also its lock
        public Transaction? Ambient { get; set; }
        public bool Saving { get; set; }
    }

    // Static: options, and with them the interceptor, can be built once per scope.
    private static readonly ConditionalWeakTable<IModel, ModelTables> Models = [];
    private readonly ConditionalWeakTable<DbContext, Pending> _pending = [];

    private static bool HasWord(string sql, string word)
    {
        for (var i = 0; (i = sql.IndexOf(word, i, StringComparison.OrdinalIgnoreCase)) >= 0; i++)
        {
            if ((i == 0 || !IsWord(sql[i - 1])) && (i + word.Length == sql.Length || !IsWord(sql[i + word.Length]))) return true;
        }

        return false;

        static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';
    }

    // FromSql can write too: "UPDATE ... RETURNING".
    private static bool Writes(DbCommand command, CommandSource source) => source switch
    {
        CommandSource.LinqQuery => false,
        CommandSource.FromSqlQuery => HasWord(command.CommandText, "INSERT") || HasWord(command.CommandText, "UPDATE")
            || HasWord(command.CommandText, "DELETE") || HasWord(command.CommandText, "MERGE"),
        _ => true,
    };

    private void Executing(DbCommand command, CommandEventData data)
    {
        if (data.Context is not { } context) return;
        var writes = Writes(command, data.CommandSource);
        var reads = TableReads.Current.Value;
        if (!writes && reads is null) return;
        var tags = Models.GetValue(context.Model, static model => new ModelTables(model)).Tags(command.CommandText, data.CommandSource);
        if (tags.Length == 0) return;
        reads?.Add(tags);
        if (!writes) return;
        var pending = _pending.GetOrCreateValue(context);
        lock (pending.Tags) pending.Tags.UnionWith(tags);
    }

    // The tags to remove now; those written inside a transaction wait for its commit.
    private string[] Written(DbContext? context)
    {
        if (context is null || !_pending.TryGetValue(context, out var pending) || context.Database.CurrentTransaction is not null) return [];
        if ((context.Database.GetEnlistedTransaction() ?? Transaction.Current) is not { } ambient) return Take(pending);
        lock (pending.Tags)
        {
            if (pending.Tags.Count == 0 || ambient.Equals(pending.Ambient)) return [];
            pending.Ambient = ambient;
        }

        ambient.TransactionCompleted += (_, e) =>
        {
            lock (pending.Tags) pending.Ambient = null;
            var tags = Take(pending);
            if (e.Transaction?.TransactionInformation.Status != TransactionStatus.Aborted) _ = RemoveAsync(context, tags); // also when in doubt
        };
        return [];
    }

    private static string[] Take(Pending pending)
    {
        lock (pending.Tags)
        {
            string[] tags = [.. pending.Tags];
            pending.Tags.Clear();
            return tags;
        }
    }

    private string[] Ended(DbContext? context) => context is not null && _pending.TryGetValue(context, out var pending) ? Take(pending) : [];

    // The data is committed: neither a cancelled request nor a cache that fails may look like a failed write.
    private async Task RemoveAsync(DbContext? context, string[] tags)
    {
        foreach (var tag in tags)
        {
            try
            {
                await cache.RemoveByTagAsync(tag, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                try
                {
                    if (context?.GetService<ILoggerFactory>().CreateLogger("Inertia.Net.Cache") is { } logger) LogRemoveFailed(logger, exception, tag);
                }
                catch (ObjectDisposedException)
                {
                    // An ambient transaction completed after its context was disposed.
                }
            }
        }
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Executing(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Executing(command, eventData);
        return new(result);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Executing(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Executing(command, eventData);
        return new(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Executing(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Executing(command, eventData);
        return new(result);
    }

    // SaveChanges reports itself below, once all its commands have run.
    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    {
        if (eventData.CommandSource != CommandSource.SaveChanges) RemoveAsync(eventData.Context, Written(eventData.Context)).GetAwaiter().GetResult();
        return result;
    }

    public override async ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        if (eventData.CommandSource != CommandSource.SaveChanges) await RemoveAsync(eventData.Context, Written(eventData.Context)).ConfigureAwait(false);
        return result;
    }

    // A query that writes has committed only once its rows are read.
    public override InterceptionResult DataReaderDisposing(DbCommand command, DataReaderDisposingEventData eventData, InterceptionResult result)
    {
        if (eventData.Context is { } context && _pending.TryGetValue(context, out var pending) && !pending.Saving && Written(context) is { Length: > 0 } tags)
        {
            eventData.DataReader.Close();
            RemoveAsync(context, tags).GetAwaiter().GetResult();
        }

        return result;
    }

    private void Saving(DbContext? context)
    {
        if (context is not null) _pending.GetOrCreateValue(context).Saving = true;
    }

    private string[] Saved(DbContext? context)
    {
        if (context is not null && _pending.TryGetValue(context, out var pending)) pending.Saving = false;
        return Written(context);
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
        RemoveAsync(eventData.Context, Saved(eventData.Context)).GetAwaiter().GetResult();
        return result;
    }

    public async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        await RemoveAsync(eventData.Context, Saved(eventData.Context)).ConfigureAwait(false);
        return result;
    }

    // Without a transaction, commands before the one that failed are saved.
    public void SaveChangesFailed(DbContextErrorEventData eventData) => RemoveAsync(eventData.Context, Saved(eventData.Context)).GetAwaiter().GetResult();

    public Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default) =>
        RemoveAsync(eventData.Context, Saved(eventData.Context));

    public void SaveChangesCanceled(DbContextEventData eventData) => RemoveAsync(eventData.Context, Saved(eventData.Context)).GetAwaiter().GetResult();

    public Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default) =>
        RemoveAsync(eventData.Context, Saved(eventData.Context));

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) =>
        RemoveAsync(eventData.Context, Ended(eventData.Context)).GetAwaiter().GetResult();

    public Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default) =>
        RemoveAsync(eventData.Context, Ended(eventData.Context));

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => _ = Ended(eventData.Context);

    public Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        _ = Ended(eventData.Context);
        return Task.CompletedTask;
    }

    [LoggerMessage(2, LogLevel.Error, "Removing the cached props tagged {Tag} after a write failed; they show the old data until they expire.")]
    private static partial void LogRemoveFailed(ILogger logger, Exception exception, string tag);
}
