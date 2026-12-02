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

        return new Page<T>(data, request.Page, request.PerPage, source.Count, !request.IsBeyondMaxPage && skip + length < source.Count, pageName ?? request.PageName);
    }

    /// <summary>Pages data fetched by a delegate, optionally including a total count.</summary>
    /// <remarks>
    /// The count runs only when the page does not already give the total: it is skipped on a first page with no more rows and on a
    /// last page that has rows. Offsets above <c>int.MaxValue</c> return an empty page without fetching; the optional count still runs.
    /// A page beyond <see cref="PaginationOptions.MaxPage"/> is empty too, and its count does not run (the total is null).
    /// </remarks>
    public static async Task<Page<T>> PaginateAsync<T>(PageRequest request,
        Func<int, int, CancellationToken, Task<IReadOnlyList<T>>> fetch,
        Func<CancellationToken, Task<long>>? count = null, string? pageName = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(fetch);
        Validate(request.Page, request.PerPage);
        var skip = (long)(request.Page - 1) * request.PerPage;
        ct.ThrowIfCancellationRequested();
        if (request.IsBeyondMaxPage)
        {
            return new Page<T>([], request.Page, request.PerPage, null, false, pageName ?? request.PageName);
        }

        var rows = skip > int.MaxValue
            ? Array.Empty<T>()
            : await fetch((int)skip, request.PerPage + 1, ct).ConfigureAwait(false);
        var hasMore = rows.Count > request.PerPage;
        var data = Trim(rows, request.PerPage, false);
        var total = count is null ? (long?)null
            : !hasMore && (data.Count > 0 || skip == 0) ? skip + data.Count
            : await count(ct).ConfigureAwait(false);
        return new Page<T>(data, request.Page, request.PerPage, total, hasMore, pageName ?? request.PageName);
    }

    /// <summary>
    /// Pages like <see cref="PaginateAsync{T}(PageRequest, Func{int, int, CancellationToken, Task{IReadOnlyList{T}}}, Func{CancellationToken, Task{long}}?, string?, CancellationToken)"/>,
    /// with a count that stops after <paramref name="countLimit"/> rows: <paramref name="countUpTo"/> gets the most rows to count.
    /// </summary>
    internal static async Task<Page<T>> PaginateCappedAsync<T>(PageRequest request, Func<int, int, CancellationToken, Task<IReadOnlyList<T>>> fetch,
        Func<long, CancellationToken, Task<long>> countUpTo, long countLimit, string? pageName, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(countLimit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(countLimit, int.MaxValue); // providers take an int row limit, and the count asks for one more
        var capped = false;
        var page = await PaginateAsync(request, fetch, async token =>
        {
            var counted = await countUpTo(countLimit + 1, token).ConfigureAwait(false);
            capped = counted > countLimit;
            return capped ? countLimit : counted;
        }, pageName, ct).ConfigureAwait(false);
        // A deep page can be past the cap: the rows on it and the one after it are known to exist.
        return capped ? page with { Total = Math.Max(countLimit, (page.To ?? 0) + (page.HasMore ? 1 : 0)), TotalIsLowerBound = true } : page;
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
