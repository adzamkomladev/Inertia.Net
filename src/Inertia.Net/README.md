# Inertia.Net

Build React, Vue or Svelte pages with ASP.NET Core and [Inertia.js v3](https://inertiajs.com). Your C# endpoint chooses a page component and supplies its data as props. Inertia returns HTML for the first visit and JSON for subsequent Inertia visits. ASP.NET Core handles routing, authentication and validation.

[Documentation](https://inertia-dotnet.temtem.dev/) · [First 10 minutes](https://inertia-dotnet.temtem.dev/docs/first-10-minutes) · [Samples](https://github.com/adzamkomladev/Inertia.Net/tree/main/samples) · [Changelog](https://github.com/adzamkomladev/Inertia.Net/blob/main/CHANGELOG.md)

## Start a new app

With the .NET 10 SDK and Node.js 22.12 or later, run the following commands to create a working React app.

```sh
dotnet new install Inertia.Net.Templates
dotnet new inertia -n MyApp --framework react
cd MyApp
npm install
dotnet watch
```

Open [the Todos page](http://localhost:5180/todos). The app starts Vite for you. Use `--framework vue` or `--framework svelte` to change the client. For .NET 11, install the .NET 11 SDK and add `--tfm net11.0` to `dotnet new inertia`.

## Add Inertia to an existing app

Install the core package in your .NET 10 or .NET 11 ASP.NET Core project. Minimal APIs are included. For controllers, add [Inertia.Net.Mvc](https://www.nuget.org/packages/Inertia.Net.Mvc). For FastEndpoints, add [Inertia.Net.FastEndpoints](https://www.nuget.org/packages/Inertia.Net.FastEndpoints). Keep all Inertia.Net packages at the same version.

```sh
dotnet add package Inertia.Net
```

In a Minimal API project, register the middleware and return a page from an endpoint in `Program.cs`.

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddInertia();
builder.Services.AddAntiforgery(o => o.HeaderName = InertiaHeaders.XsrfToken);

var app = builder.Build();
app.UseStaticFiles();
app.UseInertia();
app.UseInertiaAntiforgery();

app.MapGet("/", () => Render("Home", new InertiaProps
{
    ["message"] = "Hello from ASP.NET Core"
}));

app.Run();
```

With implicit usings enabled, the package imports `Inertia.Net` and the static methods of `Inertia.Net.Inertia`. Otherwise add `using Inertia.Net;` and `using static Inertia.Net.Inertia;`.

To display this page, follow the [quick start](https://inertia-dotnet.temtem.dev/docs/quick-start) to create the `app.html` root template and [configure your client](https://inertia-dotnet.temtem.dev/docs/client-setup) to resolve `Home`. The component receives `message` as a prop.

## Choose your next step

| Goal | Guide |
| --- | --- |
| Load only the data a visit needs | [Partial reloads](https://inertia-dotnet.temtem.dev/docs/partial-reloads), [deferred props](https://inertia-dotnet.temtem.dev/docs/deferred-props) and [cached props](https://inertia-dotnet.temtem.dev/docs/props#cached-props) |
| Build forms | [Validation](https://inertia-dotnet.temtem.dev/docs/validation-and-errors), [Precognition](https://inertia-dotnet.temtem.dev/docs/precognition) and [flash data](https://inertia-dotnet.temtem.dev/docs/flash-data) |
| Update pages in real time | [Live props over SSE or SignalR](https://inertia-dotnet.temtem.dev/docs/live-props) |
| Render on the server | [Server-side rendering](https://inertia-dotnet.temtem.dev/docs/server-side-rendering) and [embedded QuickJS or V8](https://inertia-dotnet.temtem.dev/docs/embedded-ssr) |
| Check a page contract | [TypeScript generation](https://inertia-dotnet.temtem.dev/docs/typescript) and [response assertions](https://inertia-dotnet.temtem.dev/docs/testing) |
| Prepare for production | [Native AOT](https://inertia-dotnet.temtem.dev/docs/native-aot), [performance](https://inertia-dotnet.temtem.dev/docs/performance) and [deployment](https://inertia-dotnet.temtem.dev/docs/deploying) |

See the [package guide](https://inertia-dotnet.temtem.dev/docs/installation) for optional integrations, including EF Core, MongoDB, Redis, PostgreSQL and Aspire.

## Server-side rendering

| Where JavaScript runs | New app | Inside `AddInertia(o => { ... })` |
|---|---|---|
| [Managed Node.js or Bun](https://inertia-dotnet.temtem.dev/docs/ssr-node#managed-process) | `--ssr` | `o.Ssr.UseNodeProcess()` (Node by default) |
| [External HTTP renderer](https://inertia-dotnet.temtem.dev/docs/ssr-node#external-servers) | Adapt `--ssr` | Replace `UseNodeProcess()` with `Mode` and `Urls` |
| [QuickJS in process](https://inertia-dotnet.temtem.dev/docs/embedded-ssr) | `--ssr-engine quickjs` | `o.Ssr.UseQuickJs()` with `Inertia.Net.Ssr.QuickJs` |
| [V8 in process](https://inertia-dotnet.temtem.dev/docs/embedded-ssr) | `--ssr-engine v8` | `o.Ssr.UseV8()` with `Inertia.Net.Ssr.V8` |

Choose one renderer. Build the browser assets and the matching server bundle together. Stop Vite and [verify a full page load](https://inertia-dotnet.temtem.dev/docs/server-side-rendering#verify-the-production-renderer) before enabling [caching and prewarming](https://inertia-dotnet.temtem.dev/docs/ssr-cache). The SSR templates already cache identical renders for one minute.

Start with [Preferred mode](https://inertia-dotnet.temtem.dev/docs/ssr-modes) for browser fallback. If a page must return server HTML, use `.WithSsr(SsrMode.Required)` with SSR enabled. See [failures and monitoring](https://inertia-dotnet.temtem.dev/docs/ssr-diagnostics) to tell a fallback from a successful render.

**Who waits when there’s no saved HTML?** With ordinary caching, the first visitor to `/pricing` waits for the server to build the pricing cards. With [render-behind](https://inertia-dotnet.temtem.dev/docs/render-behind), their browser gets the plan data and draws the cards. After sending the response, the server builds HTML for later visitors with matching data.

```csharp
return Render("Pricing", props).WithSsrCache(
    duration: TimeSpan.FromMinutes(10),
    staleFor: TimeSpan.Zero,
    renderBehind: true);
```

Anyone arriving before that work finishes also renders in the browser. This can shorten server response time, but a slow device may take longer to show the price. Leave render-behind off for pages where the first visitor needs HTML. `Required` and prewarm requests wait on a miss even if `o.Ssr.Cache.RenderBehind` is on. A usable stale copy is served immediately in either mode.
