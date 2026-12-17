using System.Linq.Expressions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Inertia.Net;

/// <summary>Creates pagination values from MongoDB finds (<c>collection.Find(filter)</c>).</summary>
#pragma warning disable RS0026 // The same overloads as Inertia.Net.EntityFrameworkCore's, so code moves between the two unchanged.
public static class InertiaFindFluentExtensions
{
    /// <summary>Creates a numbered page from a sorted find, optionally counting the matching documents.</summary>
    /// <remarks>Sort the find (<c>SortBy</c>) by a stable, fully unique order before calling this method. The find's skip and limit are replaced.</remarks>
    public static Task<Page<T>> ToPageAsync<T>(this IFindFluent<T, T> find, PageRequest request, bool countTotal = true, string? pageName = null, CancellationToken ct = default)
        => ToProjectedPageAsync(find, request, countTotal, pageName, ct);

    /// <summary>Creates a numbered page of projected results from a sorted find.</summary>
    /// <remarks>Apply a stable, fully unique sort before paging. The find's skip and limit are replaced.</remarks>
    public static Task<Page<TProjection>> ToProjectedPageAsync<TDocument, TProjection>(this IFindFluent<TDocument, TProjection> find, PageRequest request,
        bool countTotal = true, string? pageName = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(find);
        ArgumentNullException.ThrowIfNull(request);
        Pagination.Validate(request.Page, request.PerPage);
        if (find.Options.Sort is null)
            throw new InvalidOperationException("Sort the find before paging it");
        return Pagination.PaginateAsync(request,
            async (skip, take, token) => (IReadOnlyList<TProjection>)await find.Skip(skip).Limit(take).ToListAsync(token).ConfigureAwait(false),
            countTotal ? token => CountAsync(find, token) : null, pageName, ct);
    }

    /// <summary>
    /// Creates a numbered page from a sorted find with a total that stops counting after <paramref name="countLimit"/> documents
    /// (<c>CountOptions.Limit</c>). Past the limit, <see cref="Page{T}.TotalIsLowerBound"/> is true.
    /// </summary>
    /// <remarks>Sort the find by a stable, fully unique order before calling this method. The find's skip and limit are replaced.</remarks>
    public static Task<Page<T>> ToCappedPageAsync<T>(this IFindFluent<T, T> find, PageRequest request, long countLimit, string? pageName = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(find);
        ArgumentNullException.ThrowIfNull(request);
        Pagination.Validate(request.Page, request.PerPage);
        if (find.Options.Sort is null)
            throw new InvalidOperationException("Sort the find before paging it");
        return Pagination.PaginateCappedAsync(request,
            async (skip, take, token) => (IReadOnlyList<T>)await find.Skip(skip).Limit(take).ToListAsync(token).ConfigureAwait(false),
            (upTo, token) =>
            {
                find.Options.Skip = null;
                find.Options.Limit = (int)upTo; // CountDocuments honors the find's limit
                return find.CountDocumentsAsync(token);
            }, countLimit, pageName, ct);
    }

    /// <summary>Creates a cursor page, sorting the find by one unique key: <c>ToCursorPageAsync(p =&gt; p.Id, request)</c>.</summary>
    /// <remarks>
    /// The find must be unsorted; the keyset condition is added to its filter. Keys may be <see cref="ObjectId"/> or a type the cursor
    /// codec supports (<c>int</c>, <c>long</c>, <c>string</c>, <c>Guid</c>, <c>DateTime</c>, <c>DateTimeOffset</c>, <c>decimal</c>, <c>double</c>, <c>bool</c>).
    /// </remarks>
    public static Task<CursorPage<T>> ToCursorPageAsync<T, TKey>(this IFindFluent<T, T> find, Expression<Func<T, TKey>> key, CursorRequest request,
        bool descending = false, string? cursorName = null, CancellationToken ct = default) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(key);
        return Keyset<T, TKey, TKey>.PageAsync(find, key, null, request, descending, cursorName, ct);
    }

    /// <summary>Creates a cursor page, sorting the find by a key and a unique tie-breaker: <c>ToCursorPageAsync(p =&gt; p.CreatedAt, p =&gt; p.Id, request)</c>.</summary>
    /// <remarks>The find must be unsorted. Both fields use the requested direction.</remarks>
    public static Task<CursorPage<T>> ToCursorPageAsync<T, TKey, TTie>(this IFindFluent<T, T> find, Expression<Func<T, TKey>> key, Expression<Func<T, TTie>> tieBreaker,
        CursorRequest request, bool descending = false, string? cursorName = null, CancellationToken ct = default) where TKey : notnull where TTie : notnull
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(tieBreaker);
        return Keyset<T, TKey, TTie>.PageAsync(find, key, tieBreaker, request, descending, cursorName, ct);
    }

    /// <summary>
    /// Creates a cursor page sorted by any number of keys, each ascending or descending:
    /// <c>find.ToCursorPageAsync(new CursorOrder&lt;Post&gt;().Descending(p =&gt; p.Score).Ascending(p =&gt; p.Id), request)</c>.
    /// </summary>
    /// <remarks>The find must be unsorted; the keyset condition is added to its filter. The keys together must be unique.</remarks>
    public static Task<CursorPage<T>> ToCursorPageAsync<T>(this IFindFluent<T, T> find, CursorOrder<T> order, CursorRequest request,
        string? cursorName = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(find);
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(request);
        Pagination.Validate(1, request.PerPage);
        if (find.Options.Sort is not null)
            throw new InvalidOperationException("Cursor pagination applies its own sort; remove SortBy before calling ToCursorPageAsync.");
        order.Validate();
        foreach (var key in order.Keys)
        {
            if (key.Type != typeof(ObjectId)) CursorCodec.ValidateType(key.Type);
        }

        var name = cursorName ?? request.CursorName;
        var keys = order.Keys;
        var filter = find.Filter;
        return Pagination.FirstPageOnRejectedCursorAsync(request, current =>
        {
            find.Filter = filter;
            return OrderedKeyset<T>.FetchAsync(find, keys, current, name, ct);
        }, Keyset.Rejected);
    }

    /// <summary>
    /// Creates a two-key cursor page using a server-side projection. Both sort keys must be present in the projected row;
    /// <paramref name="projectedKey"/> and <paramref name="projectedTieBreaker"/> read them to create compatible cursors.
    /// </summary>
    public static Task<CursorPage<TProjection>> ToProjectedCursorPageAsync<TDocument, TProjection, TKey, TTie>(
        this IFindFluent<TDocument, TDocument> find, Expression<Func<TDocument, TKey>> key, Expression<Func<TDocument, TTie>> tieBreaker,
        Expression<Func<TDocument, TProjection>> projection, Func<TProjection, TKey> projectedKey, Func<TProjection, TTie> projectedTieBreaker,
        CursorRequest request, bool descending = false, string? cursorName = null, CancellationToken ct = default)
        where TKey : notnull where TTie : notnull
    {
        ArgumentNullException.ThrowIfNull(find);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(tieBreaker);
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(projectedKey);
        ArgumentNullException.ThrowIfNull(projectedTieBreaker);
        return Keyset<TDocument, TKey, TTie>.PageAsync(find.Project(projection), key, tieBreaker,
            new Keyset<TDocument, TKey, TTie>.Encoder<TProjection>(projectedKey, projectedTieBreaker), request, descending, cursorName, ct);
    }

    // CountDocuments honors the find's skip and limit, which the page query has just set: count the filter alone.
    private static Task<long> CountAsync<TDocument, TProjection>(IFindFluent<TDocument, TProjection> find, CancellationToken ct)
    {
        find.Options.Skip = null;
        find.Options.Limit = null;
        return find.CountDocumentsAsync(ct);
    }
}
#pragma warning restore RS0026

internal static class Keyset
{
    // The driver cannot serialize a decoded cursor value into the keyset filter.
    public static readonly Func<Exception, bool> Rejected = static e => e is BsonSerializationException;
}

/// <summary>
/// Keyset paging on a find. A cursor holds the last row's key values; an <see cref="ObjectId"/> is held as its 24-character string, as the
/// cursor codec has no driver dependency.
/// </summary>
internal static class Keyset<T, TKey, TTie> where TKey : notnull where TTie : notnull
{
    public static Task<CursorPage<T>> PageAsync(IFindFluent<T, T> find, Expression<Func<T, TKey>> key, Expression<Func<T, TTie>>? tieBreaker,
        CursorRequest request, bool descending, string? cursorName, CancellationToken ct) =>
        PageAsync(find, key, tieBreaker, new Encoder<T>(KeyReader.For(key), tieBreaker is null ? null : KeyReader.For(tieBreaker)),
            request, descending, cursorName, ct);

    public static Task<CursorPage<TRow>> PageAsync<TRow>(IFindFluent<T, TRow> find, Expression<Func<T, TKey>> key, Expression<Func<T, TTie>>? tieBreaker,
        Encoder<TRow> encoder, CursorRequest request, bool descending, string? cursorName, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(find);
        ArgumentNullException.ThrowIfNull(request);
        Pagination.Validate(1, request.PerPage);
        if (find.Options.Sort is not null)
            throw new InvalidOperationException("Cursor pagination applies its own sort; remove SortBy before calling ToCursorPageAsync.");
        Validate<TKey>();
        if (tieBreaker is not null) Validate<TTie>();
        var name = cursorName ?? request.CursorName;
        var filter = find.Filter;
        return Pagination.FirstPageOnRejectedCursorAsync(request, current =>
        {
            find.Filter = filter;
            return FetchAsync(find, key, tieBreaker, encoder, current, descending, name, ct);
        }, Keyset.Rejected);
    }

    private static async Task<CursorPage<TRow>> FetchAsync<TRow>(IFindFluent<T, TRow> find, Expression<Func<T, TKey>> key, Expression<Func<T, TTie>>? tieBreaker,
        Encoder<TRow> encoder, CursorRequest request, bool descending, string cursorName, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var after = Decode(request.Cursor, tieBreaker is not null);
        if (after is null) request.LogInvalidCursor();
        var before = after?.Direction == CursorDirection.Before;
        var (filter, sort) = Build(key, tieBreaker, after, descending);
        if (filter is not null) find.Filter &= filter;
        var rows = await find.Sort(sort).Limit(request.PerPage + 1).ToListAsync(ct).ConfigureAwait(false);
        return Pagination.CreateCursorPage(rows, request.PerPage, before, after is not null, after is null ? null : request.Cursor, cursorName,
            encoder);
    }

    /// <summary>The keyset condition (null on the first page) and the sort: reversed for a <see cref="CursorDirection.Before"/> cursor.</summary>
    internal static (FilterDefinition<T>? Filter, SortDefinition<T> Sort) Build(Expression<Func<T, TKey>> key, Expression<Func<T, TTie>>? tieBreaker,
        Position? position, bool descending)
    {
        var filters = Builders<T>.Filter;
        var sorts = Builders<T>.Sort;
        var down = descending ^ position?.Direction == CursorDirection.Before;
        var keyField = new ExpressionFieldDefinition<T, TKey>(key);
        var sort = down ? sorts.Descending(new ExpressionFieldDefinition<T>(key)) : sorts.Ascending(new ExpressionFieldDefinition<T>(key));
        if (tieBreaker is not null)
        {
            sort = down ? sort.Descending(new ExpressionFieldDefinition<T>(tieBreaker)) : sort.Ascending(new ExpressionFieldDefinition<T>(tieBreaker));
        }

        if (position is not { } at)
        {
            return (null, sort);
        }

        var past = down ? filters.Lt(keyField, at.Key) : filters.Gt(keyField, at.Key);
        if (tieBreaker is null)
        {
            return (past, sort);
        }

        var tieField = new ExpressionFieldDefinition<T, TTie>(tieBreaker);
        var tied = filters.And(filters.Eq(keyField, at.Key), down ? filters.Lt(tieField, at.Tie!) : filters.Gt(tieField, at.Tie!));
        return (filters.Or(past, tied), sort);
    }

    internal readonly record struct Position(CursorDirection Direction, TKey Key, TTie? Tie);

    private static Position? Decode(string? cursor, bool composite)
    {
        try
        {
            if (!composite)
            {
                return Codec<TKey>.IsObjectId
                    ? CursorCodec.Decode<string>(cursor) is { } id ? new(id.Direction, Codec<TKey>.Parse(id.Value), default) : null
                    : CursorCodec.Decode<TKey>(cursor) is { } value ? new(value.Direction, value.Value, default) : null;
            }

            return (Codec<TKey>.IsObjectId, Codec<TTie>.IsObjectId) switch
            {
                (false, false) => CursorCodec.Decode<TKey, TTie>(cursor) is { } c ? new(c.Cursor.Direction, c.Cursor.Value, c.TieBreaker) : null,
                (true, false) => CursorCodec.Decode<string, TTie>(cursor) is { } c ? new(c.Cursor.Direction, Codec<TKey>.Parse(c.Cursor.Value), c.TieBreaker) : null,
                (false, true) => CursorCodec.Decode<TKey, string>(cursor) is { } c ? new(c.Cursor.Direction, c.Cursor.Value, Codec<TTie>.Parse(c.TieBreaker)) : null,
                (true, true) => CursorCodec.Decode<string, string>(cursor) is { } c ? new(c.Cursor.Direction, Codec<TKey>.Parse(c.Cursor.Value), Codec<TTie>.Parse(c.TieBreaker)) : null,
            };
        }
        catch (FormatException)
        {
            return null; // a cursor whose ObjectId does not parse: invalid, like any tampered cursor
        }
    }

    private static void Validate<TValue>()
    {
        if (Nullable.GetUnderlyingType(typeof(TValue)) is not null)
            throw new NotSupportedException("Keyset paging needs non-null keys: sort by a non-null field and add a unique tie-breaker.");
        if (!Codec<TValue>.IsObjectId) CursorCodec.ValidateType<TValue>();
    }

    internal readonly struct Encoder<TRow>(Func<TRow, TKey> key, Func<TRow, TTie>? tieBreaker) : ICursorEncoder<TRow>
    {
        public string Encode(TRow row, CursorDirection direction)
        {
            var k = key(row);
            if (tieBreaker is null)
            {
                return Codec<TKey>.IsObjectId ? CursorCodec.Encode(new Cursor<string>(direction, k.ToString()!)) : CursorCodec.Encode(new Cursor<TKey>(direction, k));
            }

            var t = tieBreaker(row);
            return (Codec<TKey>.IsObjectId, Codec<TTie>.IsObjectId) switch
            {
                (false, false) => CursorCodec.Encode(new Cursor<TKey>(direction, k), t),
                (true, false) => CursorCodec.Encode(new Cursor<string>(direction, k.ToString()!), t),
                (false, true) => CursorCodec.Encode(new Cursor<TKey>(direction, k), t.ToString()!),
                (true, true) => CursorCodec.Encode(new Cursor<string>(direction, k.ToString()!), t.ToString()!),
            };
        }
    }
}

internal static class Codec<TValue>
{
    public static readonly bool IsObjectId = typeof(TValue) == typeof(ObjectId);

    public static TValue Parse(string value) => ObjectId.Parse(value) is TValue id ? id : throw new InvalidOperationException($"{typeof(TValue)} is not ObjectId.");
}

/// <summary>Keyset paging on a find by a <see cref="CursorOrder{T}"/>; an <see cref="ObjectId"/> key is held as its string in the cursor.</summary>
internal static class OrderedKeyset<T>
{
    public static async Task<CursorPage<T>> FetchAsync(IFindFluent<T, T> find, IReadOnlyList<CursorOrderKey<T>> order, CursorRequest request,
        string cursorName, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var position = Decode(request.Cursor, order);
        if (position is null) request.LogInvalidCursor();
        var (filter, sort) = Build(order, position);
        if (filter is not null) find.Filter &= filter;
        var before = position?.Direction == CursorDirection.Before;
        var rows = await find.Sort(sort).Limit(request.PerPage + 1).ToListAsync(ct).ConfigureAwait(false);
        return Pagination.CreateCursorPage(rows, request.PerPage, before, position is not null, position is null ? null : request.Cursor, cursorName,
            new OrderEncoder<T>(order, static value => value is ObjectId id ? id.ToString() : value));
    }

    /// <summary>
    /// The keyset condition (null on the first page) and the sort. The condition is the lexicographic one, with each key compared in its
    /// own direction: k1 past v1, or k1 = v1 and k2 past v2, and so on. A <see cref="CursorDirection.Before"/> cursor reverses every direction.
    /// </summary>
    internal static (FilterDefinition<T>? Filter, SortDefinition<T> Sort) Build(IReadOnlyList<CursorOrderKey<T>> order,
        (CursorDirection Direction, object[] Values)? position)
    {
        var before = position?.Direction == CursorDirection.Before;
        var sorts = new List<SortDefinition<T>>(order.Count);
        var terms = new List<FilterDefinition<T>>(order.Count);
        var equal = new List<FilterDefinition<T>>(order.Count);
        for (var i = 0; i < order.Count; i++)
        {
            var part = order[i].Accept(new Part(order[i].Descending ^ before, position?.Values[i]));
            sorts.Add(part.Sort);
            if (position is null) continue;
            terms.Add(equal.Count == 0 ? part.Past! : Builders<T>.Filter.And([.. equal, part.Past!]));
            equal.Add(part.Equal!);
        }

        var sort = Builders<T>.Sort.Combine(sorts);
        return (position is null ? null : terms.Count == 1 ? terms[0] : Builders<T>.Filter.Or(terms), sort);
    }

    private static (CursorDirection Direction, object[] Values)? Decode(string? cursor, IReadOnlyList<CursorOrderKey<T>> order)
    {
        var decoded = CursorCodec.Decode(cursor, [.. order.Select(static k => k.Type == typeof(ObjectId) ? typeof(string) : k.Type)]);
        if (decoded is not { } value) return null;
        for (var i = 0; i < order.Count; i++)
        {
            if (order[i].Type != typeof(ObjectId)) continue;
            if (!ObjectId.TryParse((string)value.Values[i], out var id)) return null; // invalid, like any tampered cursor
            value.Values[i] = id;
        }

        return value;
    }

    private readonly record struct Built(SortDefinition<T> Sort, FilterDefinition<T>? Past, FilterDefinition<T>? Equal);

    // Builds one key's sort and typed filters with the key's static type, so values serialize as the field's own serializer says.
    private readonly struct Part(bool down, object? value) : ICursorKeyVisitor<T, Built>
    {
        public Built Visit<TKey>(Expression<Func<T, TKey>> key, bool descending) where TKey : notnull
        {
            var sort = down ? Builders<T>.Sort.Descending(new ExpressionFieldDefinition<T>(key)) : Builders<T>.Sort.Ascending(new ExpressionFieldDefinition<T>(key));
            if (value is null) return new(sort, null, null);
            var field = new ExpressionFieldDefinition<T, TKey>(key);
            var typed = (TKey)value;
            var filters = Builders<T>.Filter;
            return new(sort, down ? filters.Lt(field, typed) : filters.Gt(field, typed), filters.Eq(field, typed));
        }
    }
}
