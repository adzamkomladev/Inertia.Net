# Trial code behind the 25 December 2026 plan

Throwaway prototypes, kept so the numbers in [the plan](../../plan-performance-features-2026-12-25.md) can be repeated. They are not library code and are not built by the solution. They ran against `main` at `c6ad098` (v1.14.4).

| Folder | What it tests |
|---|---|
| `browser/` | A React page and ASP.NET Core app: `skew.cjs` (reloads after a deploy), `delta.cjs` and `same.cjs` (unchanged props and row changes), `defer.cjs` (early fetch and grace period) |
| `ef-tables/` | Learning which tables a prop reads and a request writes |
| `checks/` | A warm cached deferred prop, a partial reload with an old version, and hashing against compression |
| `http/` | Response compression cost, and memory after a burst under four GC settings |

The project files are not included. Each app needs a `net10.0` project (`net11.0` for `http/`) that references `src/Inertia.Net`, except `ef-tables/`, which needs only `Microsoft.EntityFrameworkCore.Sqlite`. `browser/` was bundled with the `node_modules` of `samples/MinimalApi.React.QuickJs`, and `pw.cjs` holds an absolute path to the Playwright install.
