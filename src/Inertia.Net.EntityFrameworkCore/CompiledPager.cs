using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;

namespace Inertia.Net;

/// <summary>
/// Numbered pages from an EF Core query compiled once: keep the pager in a static field and call it per request. A compiled query skips
/// EF's per-call expression work, which <c>ToPageAsync</c> on an <see cref="IQueryable{T}"/> repeats on every request
/// (about 30% less time and 26% fewer allocations per page in the SQLite probe). Like any EF compiled query, a pager serves the one
/// model of its context type.
/// </summary>
/// <example><code>
/// static readonly CompiledPager&lt;AppDb, Post&gt; Posts = InertiaCompiledPager.Create((AppDb db) =&gt; db.Posts.OrderByDescending(p =&gt; p.Id));
/// var page = await Posts.ToPageAsync(db, PageRequest.From(http), ct: ct);
/// </code></example>
public static partial class InertiaCompiledPager
{
    /// <summary>Compiles the page and count queries of an ordered query.</summary>
    /// <param name="query">The ordered query, built from the context only. Order by a stable, fully unique key.</param>
    public static CompiledPager<TContext, T> Create<TContext, T>(Expression<Func<TContext, IQueryable<T>>> query) where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(query);
        var parameter = Expression.Parameter(typeof(int), "__inertia_unused");
        var pager = Compile<TContext, int, T>(Expression.Lambda<Func<TContext, int, IQueryable<T>>>(query.Body, query.Parameters[0], parameter));
        return new(pager);
    }

    /// <summary>Compiles the page and count queries of an ordered query that takes one value, such as a user id or a search term.</summary>
    /// <param name="query">The ordered query, built from the context and the value. Order by a stable, fully unique key.</param>
    public static CompiledPager<TContext, TParam, T> Create<TContext, TParam, T>(Expression<Func<TContext, TParam, IQueryable<T>>> query) where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(query);
        return new(Compile(query));
    }

    private static readonly MethodInfo Skip = new Func<IQueryable<object>, int, IQueryable<object>>(Queryable.Skip).Method.GetGenericMethodDefinition();
    private static readonly MethodInfo Take = new Func<IQueryable<object>, int, IQueryable<object>>(Queryable.Take).Method.GetGenericMethodDefinition();
    private static readonly MethodInfo LongCount = new Func<IQueryable<object>, long>(Queryable.LongCount).Method.GetGenericMethodDefinition();

    private static Pager<TContext, TParam, T> Compile<TContext, TParam, T>(Expression<Func<TContext, TParam, IQueryable<T>>> query) where TContext : DbContext
    {
        if (!QueryOrdering.IsOrdered(query.Body))
            throw new InvalidOperationException("Order the query before paging it");
        var (db, value) = (query.Parameters[0], query.Parameters[1]);
        // EF binds compiled-query parameters by name: these must not collide with the parameters of the caller's query.
        var skip = Expression.Parameter(typeof(int), "__inertia_skip");
        var take = Expression.Parameter(typeof(int), "__inertia_take");
        var page = Expression.Call(Take.MakeGenericMethod(typeof(T)), Expression.Call(Skip.MakeGenericMethod(typeof(T)), query.Body, skip), take);
        var rows = EF.CompileAsyncQuery(Expression.Lambda<Func<TContext, TParam, int, int, IQueryable<T>>>(page, db, value, skip, take));
        // The token parameter makes the compiled count cancellable, as LongCountAsync(token) is.
        var token = Expression.Parameter(typeof(CancellationToken), "__inertia_ct");
        var count = EF.CompileAsyncQuery(Expression.Lambda<Func<TContext, TParam, CancellationToken, long>>(
            Expression.Call(LongCount.MakeGenericMethod(typeof(T)), query.Body), db, value, token));
        return new(rows, count);
    }
}

internal sealed class Pager<TContext, TParam, T>(Func<TContext, TParam, int, int, IAsyncEnumerable<T>> rows, Func<TContext, TParam, CancellationToken, Task<long>> count)
{
    public Task<Page<T>> PageAsync(TContext db, TParam value, PageRequest request, bool countTotal, string? pageName, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(request);
        Pagination.Validate(request.Page, request.PerPage);
        return Pagination.PaginateAsync(request, async (skip, take, token) =>
        {
            var list = new List<T>(take);
            await foreach (var row in rows(db, value, skip, take).WithCancellation(token).ConfigureAwait(false)) list.Add(row);
            return (IReadOnlyList<T>)list;
        }, countTotal ? token => count(db, value, token) : null, pageName, ct);
    }
}

/// <summary>A compiled numbered pager (see <see cref="InertiaCompiledPager.Create{TContext, T}"/>). Thread-safe: share one instance.</summary>
public sealed class CompiledPager<TContext, T> where TContext : DbContext
{
    private readonly Pager<TContext, int, T> _pager;

    internal CompiledPager(Pager<TContext, int, T> pager) => _pager = pager;

    /// <summary>Creates a numbered page with the context of this request, counting the total unless <paramref name="countTotal"/> is false.</summary>
    public Task<Page<T>> ToPageAsync(TContext db, PageRequest request, bool countTotal = true, string? pageName = null, CancellationToken ct = default) =>
        _pager.PageAsync(db, 0, request, countTotal, pageName, ct);
}

/// <summary>A compiled numbered pager that takes one value (see <see cref="InertiaCompiledPager.Create{TContext, TParam, T}"/>). Thread-safe: share one instance.</summary>
public sealed class CompiledPager<TContext, TParam, T> where TContext : DbContext
{
    private readonly Pager<TContext, TParam, T> _pager;

    internal CompiledPager(Pager<TContext, TParam, T> pager) => _pager = pager;

    /// <summary>Creates a numbered page for <paramref name="value"/> with the context of this request.</summary>
    public Task<Page<T>> ToPageAsync(TContext db, TParam value, PageRequest request, bool countTotal = true, string? pageName = null, CancellationToken ct = default) =>
        _pager.PageAsync(db, value, request, countTotal, pageName, ct);
}
