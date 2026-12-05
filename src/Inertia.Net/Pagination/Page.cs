namespace Inertia.Net;

internal interface IPaginatedValue;

/// <summary>A numbered page of data.</summary>
public sealed record Page<T> : IProvidesScrollMetadata, IPaginatedValue
{
    /// <summary>Creates a numbered page.</summary>
    public Page(IReadOnlyList<T> data, int currentPage, int perPage, long? total, bool hasMore, string pageName = "page")
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentOutOfRangeException.ThrowIfLessThan(currentPage, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(perPage, 1);
        if (total < 0) throw new ArgumentOutOfRangeException(nameof(total));
        Data = data;
        CurrentPage = currentPage;
        PerPage = perPage;
        Total = total;
        HasMore = hasMore;
        PageName = pageName;
    }

    /// <summary>The page's items.</summary>
    public IReadOnlyList<T> Data { get; init; }
    /// <summary>The current page number.</summary>
    public int CurrentPage { get; init; }
    /// <summary>The requested page size.</summary>
    public int PerPage { get; init; }
    /// <summary>The total item count, if counted. With <see cref="TotalIsLowerBound"/>, at least this many items exist.</summary>
    public long? Total { get; init; }
    /// <summary>
    /// Whether <see cref="Total"/> is a lower bound: a count capped with <c>countLimit</c> stopped there, so show it as "1,000+".
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] // only when true, so uncapped pages keep their shape
    public bool TotalIsLowerBound { get; init; }
    /// <summary>The last page number, if counted exactly; never past <see cref="PaginationOptions.MaxPage"/>, which is not served.</summary>
    public long? LastPage => Total is long total && !TotalIsLowerBound
        ? Math.Min(Math.Max(1, total / PerPage + (total % PerPage == 0 ? 0 : 1)), MaxPage ?? long.MaxValue)
        : null;

    // PaginationOptions.MaxPage of the request the page was made for.
    internal int? MaxPage { get; init; }
    /// <summary>The one-based index of the first item, or null for an empty page.</summary>
    public long? From => Data.Count == 0 ? null : ((long)CurrentPage - 1) * PerPage + 1;
    /// <summary>The one-based index of the last item, or null for an empty page.</summary>
    public long? To => From is long from ? from + Data.Count - 1 : null;
    /// <summary>Whether another page exists.</summary>
    public bool HasMore { get; init; }
    /// <summary>The page query parameter name.</summary>
    public string PageName { get; init; }
    /// <inheritdoc />
    public ScrollMetadata GetScrollMetadata()
    {
        var metadata = ScrollMetadata.FromPage(CurrentPage, HasMore && CurrentPage < int.MaxValue, PageName);
        // Past the ceiling every page is empty: the previous page worth loading is the last one served.
        return CurrentPage > MaxPage ? metadata with { PreviousPage = MaxPage } : metadata;
    }
}
