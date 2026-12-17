namespace Inertia.Net;

/// <summary>Creates offset and cursor pages from materialized data or fetch delegates.</summary>
public static class Pagination
{
    /// <summary>Pages a materialized source and includes its total count.</summary>
    public static Page<T> Paginate<T>(IReadOnlyList<T> source, PageRequest request, string? pageName = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        Validate(request.Page, request.PerPage);
        var skip = (long)(request.Page - 1) * request.PerPage;
        var length = skip >= source.Count || request.IsBeyondMaxPage ? 0 : (int)Math.Min(request.PerPage, source.Count - skip);
        var data = new T[length];
        for (var i = 0; i < length; i++)
        {
            data[i] = source[(int)skip + i];
        }

        return new Page<T>(data, request.Page, request.PerPage, source.Count, !request.IsAtMaxPage && skip + length < source.Count, pageName ?? request.PageName)
        {
            MaxPage = request.MaxPage,
        };
    }

    /// <summary>Pages data fetched by a delegate, optionally including a total count.</summary>
    /// <remarks>
    /// The count runs only when the page does not already give the total: it is skipped on a first page with no more rows and on a
    /// last page that has rows. Offsets above <c>int.MaxValue</c> return an empty page without fetching; the optional count still runs.
    /// A page beyond <see cref="PaginationOptions.MaxPage"/> is empty too, and its count does not run (the total is null).
    /// </remarks>
    public static Task<Page<T>> PaginateAsync<T>(PageRequest request,
        Func<int, int, CancellationToken, Task<IReadOnlyList<T>>> fetch,
        Func<CancellationToken, Task<long>>? count = null, string? pageName = null, CancellationToken ct = default) =>
        FetchNumberedPageAsync(request, fetch, count, null, null, pageName, ct);

    private static async Task<Page<T>> FetchNumberedPageAsync<T>(PageRequest request,
        Func<int, int, CancellationToken, Task<IReadOnlyList<T>>> fetch, Func<CancellationToken, Task<long>>? count,
        Func<long, CancellationToken, Task<long>>? countUpTo, long? countLimit, string? pageName, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(fetch);
        Validate(request.Page, request.PerPage);
        var skip = (long)(request.Page - 1) * request.PerPage;
        ct.ThrowIfCancellationRequested();
        if (request.IsBeyondMaxPage)
        {
            return new Page<T>([], request.Page, request.PerPage, null, false, pageName ?? request.PageName) { MaxPage = request.MaxPage };
        }

        var rows = skip > int.MaxValue
            ? Array.Empty<T>()
            : await fetch((int)skip, request.PerPage + 1, ct).ConfigureAwait(false);
        var hasMore = rows.Count > request.PerPage;
        var data = Trim(rows, request.PerPage, false);
        long? total = null;
        var lowerBound = false;
        if (count is not null || countUpTo is not null)
        {
            if (!hasMore && (data.Count > 0 || skip == 0))
            {
                total = skip + data.Count;
            }
            else if (countLimit is { } limit)
            {
                var observed = hasMore ? skip + data.Count + 1 : 0;
                var counted = observed > limit ? observed : await countUpTo!(limit + 1, ct).ConfigureAwait(false);
                lowerBound = counted > limit;
                total = lowerBound ? Math.Max(observed, limit) : counted;
            }
            else
            {
                total = await count!(ct).ConfigureAwait(false);
            }
        }

        return new Page<T>(data, request.Page, request.PerPage, total, hasMore && !request.IsAtMaxPage, pageName ?? request.PageName)
        {
            TotalIsLowerBound = lowerBound,
            MaxPage = request.MaxPage,
        };
    }

    /// <summary>
    /// Pages data fetched by a delegate with a capped total. <paramref name="countUpTo"/> must count at most the number of rows
    /// it is passed (<paramref name="countLimit"/> plus one), limiting the work at the data source.
    /// The page can prove a lower bound or exact total without calling the count delegate.
    /// </summary>
    public static Task<Page<T>> PaginateCappedAsync<T>(PageRequest request, Func<int, int, CancellationToken, Task<IReadOnlyList<T>>> fetch,
        Func<long, CancellationToken, Task<long>> countUpTo, long countLimit, string? pageName = null, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(countLimit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(countLimit, int.MaxValue); // providers take an int row limit, and the count asks for one more
        ArgumentNullException.ThrowIfNull(countUpTo);
        return FetchNumberedPageAsync(request, fetch, null, countUpTo, countLimit, pageName, ct);
    }

    /// <summary>Pages data fetched in cursor order and returns it in display order.</summary>
    public static Task<CursorPage<T>> PaginateAsync<T, TKey>(CursorRequest request, Func<T, TKey> key,
        Func<Cursor<TKey>?, int, CancellationToken, Task<IReadOnlyList<T>>> fetch,
        string? cursorName = null, CancellationToken ct = default) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(fetch);
        Validate(1, request.PerPage);
        CursorCodec.ValidateType<TKey>();
        return FetchCursorPageAsync(request, key, fetch, cursorName ?? request.CursorName, ct);
    }

    private static async Task<CursorPage<T>> FetchCursorPageAsync<T, TKey>(CursorRequest request, Func<T, TKey> key,
        Func<Cursor<TKey>?, int, CancellationToken, Task<IReadOnlyList<T>>> fetch,
        string cursorName, CancellationToken ct) where TKey : notnull
    {
        ct.ThrowIfCancellationRequested();
        var cursor = CursorCodec.Decode<TKey>(request.Cursor);
        if (cursor is null) request.LogInvalidCursor();
        var before = cursor?.Direction == CursorDirection.Before;
        var rows = await fetch(cursor, request.PerPage + 1, ct).ConfigureAwait(false);
        return CreateCursorPage<T, KeyEncoder<T, TKey>>(rows, request.PerPage, before,
            cursor is not null, cursor is null ? null : request.Cursor, cursorName, new(key));
    }

    internal static CursorPage<T> CreateCursorPage<T, TEncoder>(IReadOnlyList<T> rows, int perPage, bool before,
        bool hasCursor, string? currentCursor, string cursorName, TEncoder encoder) where TEncoder : struct, ICursorEncoder<T>
    {
        var hasMore = rows.Count > perPage;
        var data = Trim(rows, perPage, before);
        string? previous = null;
        string? next = null;
        if (data.Count > 0)
        {
            if (before ? hasMore : hasCursor)
            {
                previous = encoder.Encode(data[0], CursorDirection.Before);
            }

            if (before || hasMore)
            {
                next = encoder.Encode(data[^1], CursorDirection.After);
            }
        }

        return new CursorPage<T>(data, perPage, next, previous, hasMore, cursorName, currentCursor);
    }

    private readonly struct KeyEncoder<T, TKey>(Func<T, TKey> key) : ICursorEncoder<T>
    {
        public string Encode(T row, CursorDirection direction) => CursorCodec.Encode(new Cursor<TKey>(direction, key(row)));
    }

    /// <summary>
    /// Loads a cursor page, or the first page when the data provider rejects the decoded cursor values as parameters (Npgsql: a
    /// <see cref="DateTime"/> that is not UTC or a <see cref="DateTimeOffset"/> with an offset for <c>timestamptz</c>). Cursors this
    /// library writes come from the column, so only a hand-edited one gets there: like any invalid cursor it loads the first page.
    /// Without a cursor, the same error still surfaces.
    /// </summary>
    internal static async Task<CursorPage<T>> FirstPageOnRejectedCursorAsync<T>(CursorRequest request,
        Func<CursorRequest, Task<CursorPage<T>>> load, Func<Exception, bool> rejected)
    {
        if (string.IsNullOrEmpty(request.Cursor)) return await load(request).ConfigureAwait(false);
        try
        {
            return await load(request).ConfigureAwait(false);
        }
        // Do not retry application exceptions from projections, converters or interceptors.
        catch (Exception e) when (rejected(e))
        {
            request.LogInvalidCursor();
            return await load(request with { Cursor = null }).ConfigureAwait(false);
        }
    }

    internal static void Validate(int page, int perPage)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        if (perPage < 1 || perPage == int.MaxValue) throw new ArgumentOutOfRangeException(nameof(perPage));
    }

    private static IReadOnlyList<T> Trim<T>(IReadOnlyList<T> rows, int take, bool reverse)
    {
        var length = Math.Min(rows.Count, take);
        if (!reverse && length == rows.Count) return rows;
        var result = new T[length];
        for (var i = 0; i < length; i++)
        {
            result[i] = rows[reverse ? length - i - 1 : i];
        }
        return result;
    }
}

internal interface ICursorEncoder<T>
{
    string Encode(T row, CursorDirection direction);
}
