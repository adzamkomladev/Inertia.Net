# Inertia.Net.EntityFrameworkCore

Page EF Core queries with [Inertia.Net](https://inertia-dotnet.temtem.dev/docs/pagination). Install this package alongside an EF Core provider:

```sh
dotnet add package Inertia.Net.EntityFrameworkCore --version 1.14.5
```

The following uses an existing `AppDb` as `db`, with a `Posts` set. `request` is a `PageRequest`, `cursorRequest` is a `CursorRequest`, and `ct` is the request cancellation token.

```csharp
using Inertia.Net;
using Microsoft.EntityFrameworkCore;

var page = await db.Posts.OrderByDescending(p => p.Id)
    .ToPageAsync(request, ct: ct);
var cursorPage = await db.Posts
    .ToCursorPageAsync(p => p.CreatedAt, p => p.Id, cursorRequest,
        descending: true, ct: ct);

return Render("Feed", new InertiaProps { ["posts"] = Scroll(cursorPage) });
```

Each result contains the current group in `data`. Send a cursor marker back unchanged to request another group. `ToPageAsync` requires an ordered query and includes a count by default (not run when a first page has no more rows or a last page has rows: those give the total); `countTotal: false` skips the count, and `ToCappedPageAsync(request, countLimit: 1000)` stops it after 1,000 rows (then `TotalIsLowerBound` is true and `lastPage` is null). For a hot list, `InertiaCompiledPager.Create((AppDb db) => db.Posts.OrderBy(p => p.Id))` compiles the page and count queries once (keep it in a static field); `.ToPageAsync(db, request)` then skips EF's per-call expression work. For more than two keys or mixed directions, pass `new CursorOrder<Post>().Descending(p => p.Score).Ascending(p => p.Id)` to `ToCursorPageAsync`. `ToCursorPageAsync` requires an unordered query and applies the key and optional tie-breaker ordering itself. Both reject a query that violates its ordering rule. The results can be returned as props or passed to `Scroll(...)` for infinite scroll. A bound request or `From(...)` retains the configured page or cursor parameter name; an explicit name passed to the helper takes precedence.

Choose a stable, fully unique ordering, adding a unique tie-breaker for duplicate first keys. Nullable keys are unsupported. Cursor key types are documented in [Pagination](https://github.com/adzamkomladev/Inertia.Net#cursors); translation and ordering depend on your EF provider, for example, SQLite needs a suitable value conversion to order `DateTimeOffset`.

This package is not marked Native AOT compatible. EF Core has its own compiled-model requirements; Native AOT apps can instead use the core delegate paginators with an AOT-compatible data source. See [Pagination](https://github.com/adzamkomladev/Inertia.Net#with-ef-core).

## Compile a frequently used cursor feed

For a feed with one scalar filter and two non-null keys that are unique together, keep one pager per EF model in a static field:

```csharp
private static readonly CompiledCursorPager<AppDb, int, Post> Feed =
    InertiaCompiledPager.CreateCursor(
        (AppDb db, int tenantId) => db.Posts.Where(p => p.TenantId == tenantId),
        p => p.CreatedAt, p => p.Id, descending: true, tieBreakerDescending: true);
```

In the endpoint, use the current context and authorized tenant ID:

```csharp
return Render("Feed", new InertiaProps
{
    ["posts"] = Scroll(ct => Feed.ToCursorPageAsync(db, tenantId, cursorRequest, ct: ct))
});
```

The pager compiles separate first, next and previous queries. Leave the input unordered; each key defaults independently to ascending. The `Scroll` loader skips the query when a partial reload excludes `posts`.

## Publish live events when saving

With [live props](https://inertia-dotnet.temtem.dev/docs/live-props), map entities to events once and let `SaveChanges` publish them after the commit:

```csharp
builder.Services.AddDbContext<AppDb>((sp, options) => options
    .UseNpgsql(connectionString)
    .PublishLiveEvents(sp.GetRequiredService<IInertiaLive>(), map => map.On<Order>(o => OrderEvents.Updated(o.Id))));
```

Each event is sent without values, once per save or transaction; a rollback sends nothing. `ExecuteUpdate`, `ExecuteDelete`, raw SQL and a transaction committed outside EF Core publish nothing. A failed publish is logged and does not fail the save.

## Clear cached props when a table changes

Let the context report its reads and writes to the cache, then mark [cached props](https://inertia-dotnet.temtem.dev/docs/props#cached-props) with `TrackTables()`:

```csharp
builder.Services.AddDbContext<AppDb>((sp, options) => options
    .UseNpgsql(connectionString)
    .TrackCachedTables(sp.GetRequiredService<IInertiaCache>()));

["orders"] = Prop<AppDb, int>((db, ct) => db.Orders.CountAsync(ct))
    .Cache("order-count", TimeSpan.FromMinutes(5))
    .TrackTables(),
```

`SaveChanges`, `ExecuteUpdate`, `ExecuteDelete` and raw SQL that names a table of the model remove every tracked prop that reads the table, after the commit. The first load in each app instance only learns the tables and is not stored. Changes EF Core does not see (other applications, triggers, stored procedures, tables behind a view, a transaction committed outside EF Core) remove nothing: the cache duration is the limit, or remove `InertiaCacheTags.Table("orders")` yourself. See [Follow EF Core tables](https://inertia-dotnet.temtem.dev/docs/props#follow-ef-core-tables).

## Count limits and PostgreSQL cursors

`ToCappedPageAsync` skips the count when the rows and lookahead already prove there are strictly more matches than the cap.

For Npgsql, use a row-value comparison when both keys use the same direction and large groups share the first key:

```csharp
var page = await db.Posts.Where(p => p.Published).ToCursorPageWithComparisonAsync(
    p => p.Priority, p => p.Id, cursorRequest,
    (left, leftId, right, rightId) => EF.Functions.GreaterThan(
        ValueTuple.Create(left, leftId), ValueTuple.Create(right, rightId)),
    ct: ct);
```

The comparison describes **ascending** lexicographic order; `descending: true` and backward traversal swap operands as needed. Declare a composite index matching the filters and order, and check its execution plan. The ordinary cursor APIs and mixed-direction `CursorOrder<T>` still use the portable predicate.
