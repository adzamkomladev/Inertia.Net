using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace Inertia.Net;

public static partial class InertiaCompiledPager
{
    /// <summary>
    /// Compiles an unordered feed filtered by one scalar parameter (for example a tenant ID).
    /// Supply two non-null keys that together are unique. Each direction is independent.
    /// Keep the pager in a static field and use it with a single EF model.
    /// </summary>
    public static CompiledCursorPager<TContext, TParam, T> CreateCursor<TContext, TParam, T, TKey, TTie>(
        Expression<Func<TContext, TParam, IQueryable<T>>> query, Expression<Func<T, TKey>> key,
        Expression<Func<T, TTie>> tieBreaker, bool descending = false, bool tieBreakerDescending = false)
        where TContext : DbContext where TKey : notnull where TTie : notnull
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(tieBreaker);
        if (QueryOrdering.IsOrdered(query.Body))
            throw new InvalidOperationException("Cursor pagination applies its own ordering; remove OrderBy before compiling.");
        CursorCodec.ValidateType<TKey>();
        CursorCodec.ValidateType<TTie>();
        var read = new InertiaQueryableExtensions.CompositeEncoder<T, TKey, TTie>(KeyReader.For(key), KeyReader.For(tieBreaker));
        var first = Compile(false, false);
        var next = Compile(true, false);
        var previous = Compile(true, true);
        return new((db, value, request, name, ct) =>
            InertiaQueryableExtensions.LoadCursorAsync(request, current => LoadAsync(db, value, current, name, ct)));

        Func<TContext, TParam, TKey, TTie, int, IAsyncEnumerable<T>> Compile(bool hasCursor, bool before)
        {
            // EF binds compiled parameters by name, including the caller's filter.
            ParameterExpression Parameter(Type type, string name) =>
                Expression.Parameter(type, query.Parameters.Any(p => p.Name == name) ? name + "_" : name);
            var boundary = Parameter(typeof(TKey), "__inertia_key");
            var tie = Parameter(typeof(TTie), "__inertia_tie");
            var take = Parameter(typeof(int), "__inertia_take");
            KeysetKey[] keys = [new(key, boundary, descending), new(tieBreaker, tie, tieBreakerDescending)];
            var ordered = KeysetExpression.Build<T>(query.Body, keys, hasCursor, before);
            var page = Expression.Call(Take.MakeGenericMethod(typeof(T)), ordered, take);
            return EF.CompileAsyncQuery(Expression.Lambda<Func<TContext, TParam, TKey, TTie, int, IQueryable<T>>>(
                page, query.Parameters[0], query.Parameters[1], boundary, tie, take));
        }

        async Task<CursorPage<T>> LoadAsync(TContext db, TParam value, CursorRequest request, string name, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var cursor = CursorCodec.Decode<TKey, TTie>(request.Cursor);
            if (cursor is null) request.LogInvalidCursor();
            var before = cursor?.Cursor.Direction == CursorDirection.Before;
            var take = request.PerPage + 1;
            var rows = cursor is { } position
                ? (before ? previous : next)(db, value, position.Cursor.Value, position.TieBreaker, take)
                : first(db, value, default!, default!, take);
            var list = new List<T>();
            await foreach (var row in rows.WithCancellation(ct).ConfigureAwait(false)) list.Add(row);
            return Pagination.CreateCursorPage(list, request.PerPage, before, cursor is not null,
                cursor is null ? null : request.Cursor, name, read);
        }
    }
}

/// <summary>A reusable compiled two-key feed with a scalar filter. Share one pager per EF model.</summary>
public sealed class CompiledCursorPager<TContext, TParam, T> where TContext : DbContext
{
    private readonly Func<TContext, TParam, CursorRequest, string, CancellationToken, Task<CursorPage<T>>> _load;

    internal CompiledCursorPager(Func<TContext, TParam, CursorRequest, string, CancellationToken, Task<CursorPage<T>>> load) => _load = load;

    /// <summary>Reads a cursor page in one query using this request's context and filter value.</summary>
    public Task<CursorPage<T>> ToCursorPageAsync(TContext db, TParam value, CursorRequest request,
        string? cursorName = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(request);
        Pagination.Validate(1, request.PerPage);
        return _load(db, value, request, cursorName ?? request.CursorName, ct);
    }
}
