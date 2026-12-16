# Inertia.Net.MongoDB

Pagination for [Inertia.Net](https://inertia-dotnet.temtem.dev/) on MongoDB finds: the same `Page<T>` and `CursorPage<T>`
values as `Inertia.Net.EntityFrameworkCore`, built from `IFindFluent<T, T>`.

```sh
dotnet add package Inertia.Net.MongoDB --version 1.14.0
```

```csharp
["users"] = await users.Find(u => u.Active).SortBy(u => u.Name).ThenBy(u => u.Id)
    .ToPageAsync((await PageRequest.BindAsync(http))!, ct: ct),
["feed"] = Scroll(token => posts.Find(p => p.Published)
    .ToCursorPageAsync(p => p.CreatedAt, p => p.Id, CursorRequest.From(http), descending: true, ct: token)),
```

- The `Scroll` loader creates the find only when the visit requests `feed`, so unrelated partial reloads skip the query.
- `ToPageAsync` needs a sorted find (skip and limit are replaced) and counts the filter with `CountDocuments` unless
  `countTotal: false`, or the page already gives the total (a first page with no more rows, a last page with rows). `ToCappedPageAsync(request,
  countLimit: 1000)` stops the count after 1,000 documents and marks the total as a lower bound.
- `ToCursorPageAsync(new CursorOrder<Post>().Descending(p => p.Score).Ascending(p => p.Id), request)` sorts by any number of keys,
  each in its own direction.
- `ToCursorPageAsync` needs an unsorted find: it adds the keyset condition to the find's filter and sorts by the key (and
  tie-breaker). Keys may be `ObjectId` (held in the cursor as its 24-character string), `int`, `long`, `string`, `Guid`,
  `DateTime`, `DateTimeOffset`, `decimal`, `double` or `bool`. A tampered or unparseable cursor starts at the first page.
- Not Native AOT compatible (the MongoDB driver is not).

### Project MongoDB lists into a DTO

Use `ToProjectedPageAsync` after `Project` when the view needs only a few fields. The sort and count still apply to the source query, and the page holds the projected type.

```csharp
var page = await articles.Find(a => a.Published)
    .SortBy(a => a.Id)
    .Project(a => new ArticleSummary(a.Id, a.Title))
    .ToProjectedPageAsync(request, ct: ct);
```

For cursor feeds over large documents, use `ToProjectedCursorPageAsync` to send a projection to MongoDB. Keep both sort keys in the projection and return their unchanged values through the two accessors:

```csharp
var feed = await posts.Find(p => p.Published).ToProjectedCursorPageAsync(
    p => p.CreatedAt, p => p.Id,
    p => new PostSummary(p.Id, p.CreatedAt, p.Title),
    row => row.CreatedAt, row => row.Id, request, ct: ct);
```

It accepts the existing cursor encoding, including `ObjectId` tie-breakers. Use a fresh, unsorted find for each page. For numbered pages, `ToCappedPageAsync` omits the count when lookahead already proves the capped lower bound.
