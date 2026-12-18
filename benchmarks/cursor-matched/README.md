# P10 · Matched EF cursor paging

## Results · 18 December 2026

[Raw trials and query plans](trials.tar.gz) · [Counts, medians and ranges](summary.txt)

The 18 fresh processes read 2,561,344 pages with exactly 2,561,344 SQL
readers. All 108 plan probes passed the ordering, cursor and index checks.
The table gives medians of three trials per row. CPU excludes the separate
PostgreSQL server process. Compare within each provider.

| Provider | Version and pager | Pages/s | B/page | App CPU µs/page | p95 µs | p99 µs |
|---|---|---:|---:|---:|---:|---:|
| SQLite | 1.13.8 regular | 6,867.83 | 26,521 | 147.02 | 231 | 359 |
| SQLite | 1.14.0 regular | 7,141.08 | 26,073 | 140.01 | 227 | 378 |
| SQLite | 1.14.0 compiled | 12,752.30 | 12,024 | 78.43 | 143 | 194 |
| PostgreSQL | 1.13.8 regular | 681.40 | 27,871 | 903.58 | 2,949 | 4,966 |
| PostgreSQL | 1.14.0 regular | 736.57 | 27,444 | 854.17 | 2,592 | 4,121 |
| PostgreSQL | 1.14.0 compiled | 849.43 | 13,400 | 633.56 | 2,338 | 3,852 |

On 1.14.0, compilation reduced median managed allocation per page by
54% on SQLite and 51% on PostgreSQL. It did not reduce the query count
or remove the tie-breaking filter. The regular pager throughput ranges
overlapped between releases. PostgreSQL's 1.13.8 p99 varied from 3,815
to 14,018 µs; do not infer a release latency ranking.

The archive replaces the hostname and local runtime directory with
generic labels. Reproduce the summary offline from this directory:

```sh
mkdir -p results/published
tar -xzf trials.tar.gz -C results/published
python3 verify.py results/published | cmp - summary.txt
```

## Reproduce the study

Run from this directory on Linux x64 with CPUs 0–7 available, Python 3, taskset,
Docker, the repository SDK and .NET 10 ASP.NET Core runtime. Keep other load off
the host. The builds resolve exact published Inertia.Net and EF adapter versions
from NuGet, using the repository's .NET 10 provider pins.

```sh
export DOTNET_ROOT=/root/.dotnet
export PATH="$DOTNET_ROOT:$PATH"
bash build.sh
python3 run.py --smoke smoke/check
python3 verify.py --smoke smoke/check
# Serialized measurement, separate from smoke:
python3 run.py results/full
python3 verify.py results/full
```

The driver pins itself to 6–7 and runs one app at a time on 0–5. It starts
one digest-pinned PostgreSQL 18 container on 0–5 with a random password and an
ephemeral port published only on IPv4 loopback. It checks affinity and readiness,
then removes that container and its anonymous storage on exit. Each app creates
its own temporary table on a single open connection. SQLite runs in memory.
No external database credentials or persistent data are needed.

Each completed process writes one atomic `trial-NN.json`. Reissue the same
command after interruption to validate the existing prefix and resume. A changed
environment or invalid checkpoint stops the run; retain rejected evidence and
use a new directory. Archive `environment.json` and all trial JSON together.
The verifier requires a complete matrix by default. Smoke is a separate one-round,
one-second warmup and one-second window, for correctness only.

## Measurement

Three rounds of SQLite then PostgreSQL, each running 1.13.8 regular, 1.14.0
regular and 1.14.0 compiled. Round two reverses the entire sequence. Each of
18 fresh processes warms for five seconds and measures at least 30 seconds,
finishing the last four-page cycle. This is a serial, closed-loop EF benchmark:
the app times its own calls without HTTP, interprocess traffic per page, or
context creation. Each arm reuses a context with no tracking and either a
`CursorOrder` or a compiled pager. Regular calls build the tenant-filtered query
per page; the compiled pager accepts the same scalar tenant parameter.

Of 200,000 zero-based IDs, tenant is `id % 2` and score is integer `id / 128`.
Index and logical order are tenant equality, score descending, ID ascending.
For each tenant, generate a real cursor immediately before zero-based position
75,000, read 25 rows forward, then use that page's previous cursor to read back.
The boundary lies inside a tie; the previous page crosses a score change. Check
first pages and cursor round trips outside the window. Repeat next/previous for
tenants 0 then 1, validating every row and both cursor tokens on every call.
Require one intercepted reader per page. The verifier independently reconstructs
IDs and checks identical tokens across versions, providers and rounds.

Report page counts, pages/s, process-wide managed allocation and application CPU
per page, plus nearest-rank p50/p95/p99 in whole microseconds (floor, capped at
one second). Latency covers the pager call; throughput, allocation and CPU also
include validation and histogram updates. PostgreSQL server CPU is outside the
app counter; SQLite runs inside it. Compare within each provider. Inspect all
three raw counts and the median and range of each metric; repeat noisy studies
and avoid ranking overlapping ranges.

## Reading the plans

For each tenant and first/next/previous shape, replay the intercepted EF SQL and
integer parameters before warmup. SQLite `EXPLAIN QUERY PLAN` reports access
paths, not actual row counts. PostgreSQL `EXPLAIN (ANALYZE, BUFFERS, TIMING OFF,
COSTS OFF)` executes the query and reports rows, residual filtering, heap fetches
and buffers. The verifier checks the named index, tenant constraint, score range
for deep pages and absence of an explicit sort. PostgreSQL must return 26 rows
(including the lookahead), scanning backward for previous pages.

Inspect `Index Cond` separately from `Filter`: a score bound can skip earlier
scores while leaving work proportional to the tie group. The ID predicate breaks
ties; an index-only plan can still visit the heap for visibility checks. Compare
these plan details before attributing any difference to query compilation.

Across all three rounds, all three arms used covering searches on SQLite
3.54.0. PostgreSQL 18.7 used the same score bounds (`<= 390` next, `>= 390`
previous) and removed 24 and 40 rows respectively. Those add up to the 64
tenant rows tied at the boundary. Compilation did not eliminate that residual
work. Different tie distributions or indexes can change that cost.
