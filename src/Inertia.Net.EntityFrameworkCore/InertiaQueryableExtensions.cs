using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace Inertia.Net;

#pragma warning disable RS0026 // ToCursorPageAsync(key, ...) and ToCursorPageAsync(CursorOrder, ...) differ by type, as in Inertia.Net.MongoDB.
/// <summary>Creates pagination values from Entity Framework Core queries.</summary>
public static class InertiaQueryableExtensions
{
    internal static Task<CursorPage<T>> LoadCursorAsync<T>(CursorRequest request, Func<CursorRequest, Task<CursorPage<T>>> load) =>
        Pagination.FirstPageOnRejectedCursorAsync(request, load, static e =>
            e is InvalidCastException or ArgumentException or OverflowException or FormatException
            && e.Source is "Npgsql" or "Microsoft.Data.SqlClient" or "Microsoft.Data.Sqlite" or "MySqlConnector");

    /// <summary>Creates a numbered page from an ordered query, optionally counting its total.</summary>
    /// <remarks>Apply a stable, fully unique ordering before calling this method. The total uses a 64-bit count.</remarks>
    public static Task<Page<T>> ToPageAsync<T>(this IQueryable<T> query, PageRequest request, bool countTotal = true, string? pageName = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(request);
        Pagination.Validate(request.Page, request.PerPage);
        if (!QueryOrdering.IsOrdered(query.Expression))
            throw new InvalidOperationException("Order the query before paging it");
        return Pagination.PaginateAsync(request,
            async (skip, take, token) => (IReadOnlyList<T>)await query.Skip(skip).Take(take).ToListAsync(token).ConfigureAwait(false),
            countTotal ? token => query.LongCountAsync(token) : null, pageName, ct);
    }

    /// <summary>
    /// Creates a numbered page from an ordered query with a total that stops counting after <paramref name="countLimit"/> rows, so the
    /// middle pages of a large table do not pay for a full count. Past the limit, <see cref="Page{T}.TotalIsLowerBound"/> is true.
    /// </summary>
    /// <remarks>Apply a stable, fully unique ordering before calling this method. The count is <c>query.Take(countLimit + 1).LongCountAsync()</c>.</remarks>
    public static Task<Page<T>> ToCappedPageAsync<T>(this IQueryable<T> query, PageRequest request, long countLimit, string? pageName = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(request);
        Pagination.Validate(request.Page, request.PerPage);
        if (!QueryOrdering.IsOrdered(query.Expression))
            throw new InvalidOperationException("Order the query before paging it");
        return Pagination.PaginateCappedAsync(request,
            async (skip, take, token) => (IReadOnlyList<T>)await query.Skip(skip).Take(take).ToListAsync(token).ConfigureAwait(false),
            (upTo, token) => query.Take((int)upTo).LongCountAsync(token), countLimit, pageName, ct);
    }

    /// <summary>Creates a cursor page, ordering the query by one unique non-null key.</summary>
    /// <remarks>The query must be unordered. The database provider must translate comparison and ordering for the key type.</remarks>
    public static Task<CursorPage<T>> ToCursorPageAsync<T, TKey>(this IQueryable<T> query, Expression<Func<T, TKey>> key, CursorRequest request,
        bool descending = false, string? cursorName = null, CancellationToken ct = default) where TKey : notnull
    {
        ValidateCursorQuery(query, request);
        ArgumentNullException.ThrowIfNull(key);
        ValidateKey<TKey>();
        var reader = KeyReader.For(key);
        return LoadCursorAsync(request, current => Pagination.PaginateAsync(current, reader, async (cursor, take, token) =>
        {
            KeysetKey[] keys = [new(key, cursor is { } value ? value.Value : null, descending)];
            var ordered = KeysetExpression.Apply(query, keys, cursor is not null, cursor?.Direction == CursorDirection.Before);
            return (IReadOnlyList<T>)await ordered.Take(take).ToListAsync(token).ConfigureAwait(false);
        }, cursorName, ct));
    }

    /// <summary>Creates a cursor page, ordering the query by a non-null key and unique tie-breaker.</summary>
    /// <remarks>The query must be unordered. Both columns use the requested direction and must be translatable by the provider.</remarks>
    public static Task<CursorPage<T>> ToCursorPageAsync<T, TKey, TTie>(this IQueryable<T> query, Expression<Func<T, TKey>> key, Expression<Func<T, TTie>> tieBreaker,
        CursorRequest request, bool descending = false, string? cursorName = null, CancellationToken ct = default) where TKey : notnull where TTie : notnull
    {
        ValidateCursorQuery(query, request);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(tieBreaker);
        ValidateKey<TKey>();
        ValidateKey<TTie>();
        var name = cursorName ?? request.CursorName;
        return LoadCursorAsync(request,
            current => FetchCompositePageAsync(query, key, tieBreaker, current, descending, name, null, ct));
    }

    /// <summary>
    /// Creates a two-key cursor page using a provider-translatable strict lexicographic greater-than comparison, such as
    /// Npgsql's <c>EF.Functions.GreaterThan(ValueTuple.Create(left, leftTie), ValueTuple.Create(right, rightTie))</c>.
    /// </summary>
    /// <remarks>Both keys must be non-null and together unique. The comparison must match the database's order for both columns.</remarks>
    public static Task<CursorPage<T>> ToCursorPageWithComparisonAsync<T, TKey, TTie>(this IQueryable<T> query,
        Expression<Func<T, TKey>> key, Expression<Func<T, TTie>> tieBreaker, CursorRequest request,
        Expression<Func<TKey, TTie, TKey, TTie, bool>> greaterThan, bool descending = false, string? cursorName = null,
        CancellationToken ct = default) where TKey : notnull where TTie : notnull
    {
        ValidateCursorQuery(query, request);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(tieBreaker);
        ArgumentNullException.ThrowIfNull(greaterThan);
        ValidateKey<TKey>();
        ValidateKey<TTie>();
        var name = cursorName ?? request.CursorName;
        return LoadCursorAsync(request,
            current => FetchCompositePageAsync(query, key, tieBreaker, current, descending, name, greaterThan, ct));
    }

    /// <summary>
    /// Creates a cursor page ordered by any number of keys, each ascending or descending:
    /// <c>query.ToCursorPageAsync(new CursorOrder&lt;Post&gt;().Descending(p =&gt; p.Score).Ascending(p =&gt; p.Id), request)</c>.
    /// </summary>
    /// <remarks>The query must be unordered. Every key must be non-null and translatable by the provider, and the keys together unique.</remarks>
    public static Task<CursorPage<T>> ToCursorPageAsync<T>(this IQueryable<T> query, CursorOrder<T> order, CursorRequest request,
        string? cursorName = null, CancellationToken ct = default)
    {
        ValidateCursorQuery(query, request);
        ArgumentNullException.ThrowIfNull(order);
        order.Validate();
        foreach (var key in order.Keys) CursorCodec.ValidateType(key.Type);
        var name = cursorName ?? request.CursorName;
        var keys = order.Keys;
        return LoadCursorAsync(request, current => FetchOrderedPageAsync(query, keys, current, name, ct));
    }

    private static async Task<CursorPage<T>> FetchOrderedPageAsync<T>(IQueryable<T> query, IReadOnlyList<CursorOrderKey<T>> order,
        CursorRequest request, string cursorName, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cursor = CursorCodec.Decode(request.Cursor, [.. order.Select(static k => k.Type)]);
        if (cursor is null) request.LogInvalidCursor();
        var before = cursor?.Direction == CursorDirection.Before;
        var keys = new KeysetKey[order.Count];
        for (var i = 0; i < keys.Length; i++) keys[i] = new(order[i].Selector, cursor?.Values[i], order[i].Descending);
        var ordered = KeysetExpression.Apply(query, keys, cursor is not null, before);
        var rows = await ordered.Take(request.PerPage + 1).ToListAsync(ct).ConfigureAwait(false);
        return Pagination.CreateCursorPage(rows, request.PerPage, before, cursor is not null, cursor is null ? null : request.Cursor, cursorName,
            new OrderEncoder<T>(order));
    }

    private static async Task<CursorPage<T>> FetchCompositePageAsync<T, TKey, TTie>(IQueryable<T> query,
        Expression<Func<T, TKey>> key, Expression<Func<T, TTie>> tieBreaker, CursorRequest request,
        bool descending, string cursorName, LambdaExpression? comparison, CancellationToken ct) where TKey : notnull where TTie : notnull
    {
        ct.ThrowIfCancellationRequested();
        var cursor = CursorCodec.Decode<TKey, TTie>(request.Cursor);
        if (cursor is null) request.LogInvalidCursor();
        var before = cursor?.Cursor.Direction == CursorDirection.Before;
        KeysetKey[] keys = [
            new(key, cursor is { } value ? value.Cursor.Value : null, descending),
            new(tieBreaker, cursor is { } tie ? tie.TieBreaker : null, descending),
        ];
        var ordered = KeysetExpression.Apply(query, keys, cursor is not null, before, comparison);
        var rows = await ordered.Take(request.PerPage + 1).ToListAsync(ct).ConfigureAwait(false);
        return Pagination.CreateCursorPage<T, CompositeEncoder<T, TKey, TTie>>(rows, request.PerPage, before,
            cursor is not null, cursor is null ? null : request.Cursor, cursorName, new(KeyReader.For(key), KeyReader.For(tieBreaker)));
    }

    private static void ValidateKey<TKey>()
    {
        if (Nullable.GetUnderlyingType(typeof(TKey)) is not null)
            throw new NotSupportedException("Keyset paging needs non-null keys: order by a non-null column or coalesce the expression, and add a unique tie-breaker.");
        CursorCodec.ValidateType<TKey>();
    }

    private static void ValidateCursorQuery<T>(IQueryable<T> query, CursorRequest request)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(request);
        Pagination.Validate(1, request.PerPage);
        if (QueryOrdering.IsOrdered(query.Expression))
            throw new InvalidOperationException("Cursor pagination applies its own ordering; remove OrderBy before calling ToCursorPageAsync.");
    }

    internal readonly struct CompositeEncoder<T, TKey, TTie>(Func<T, TKey> key, Func<T, TTie> tieBreaker) : ICursorEncoder<T>
    {
        public string Encode(T row, CursorDirection direction) => CursorCodec.Encode(new Cursor<TKey>(direction, key(row)), tieBreaker(row));
    }
}
#pragma warning restore RS0026
