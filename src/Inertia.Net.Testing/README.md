# Inertia.Net.Testing

Test helpers for [Inertia.Net](https://inertia-dotnet.temtem.dev/): Laravel-style fluent assertions over Inertia responses, for any test framework. It parses JSON responses and the first-visit HTML `<script data-page>`, and throws `InertiaAssertionException` when an assertion fails.

```sh
dotnet add package Inertia.Net.Testing --version 1.15.7
```

```csharp
using Inertia.Net.Testing;

using var response = await client.InertiaGetAsync("/users");          // sends X-Inertia

await response.AssertInertiaAsync(page => page
    .Component("Users/Index")
    .Has("users", 3, first => first.Where("name", "Ann").Etc())
    .Missing("secret")
    .HasFlash("toast", "Welcome"));

// Partial reloads and deferred props:
var page = await response.GetInertiaPageAsync();
var deferred = await page.LoadDeferredPropsAsync(client, "sidebar");
var only = await page.ReloadOnlyAsync(client, "users");
// Disable automatic redirects on the client to catch a redirect to sign-in.
var samePage = await page.AssertReloadAsync(client, only: ["users"], reset: ["orders"], except: ["audit"]);
```

Optional file checks use `new AssertableInertia(page, options)`: set `InertiaTestingOptions.EnsurePagesExist = true` and add
the page folders to `PageDirectories`. The default extensions cover React, Vue and Svelte. `Component(name, false)` skips
the check; `true` forces it. Without test options, component assertions check names only.

When a response sets `preserveBigIntegers`, ordinary `Where` and `HasFlash` assertions compare `$bigint` markers as integers.
The raw page remains unchanged; without the flag, an app-authored marker remains an ordinary object.

For form redirects, keep cookies and disable automatic redirects on the client. This example uses the sample's contact form:

```csharp
client.DefaultRequestHeaders.Accept.ParseAdd("text/html");
using var form = await client.GetAsync("/contacts/create");
using var submitted = await client.InertiaRequestAsync(HttpMethod.Post, "/contacts",
    JsonContent.Create(new { name = "", email = "" }), configure: request =>
    {
        request.Headers.Referrer = new Uri(client.BaseAddress!, "/contacts/create");
        request.WithXsrfToken(form);
    });
Assert.Equal(HttpStatusCode.Redirect, submitted.StatusCode);
using var followed = await client.GetAsync("/contacts/create");
await followed.AssertInertiaAsync(p => p.HasErrors().HasError("name").HasError("email"));
```

This example uses `System.Net` and `System.Net.Http.Json`. `GetXsrfToken()` reads and URL-decodes the page's token;
`WithXsrfToken()` accepts either that token or the page response, plus optional custom cookie/header names. The client's
cookie container must retain the paired antiforgery cookie too.

`HasErrors()` and `HasError(field, message)` accept an optional named bag; `HasErrorBag()` checks its presence.
Pass client field names such as `items.0.email` directly. Assertions support string and array messages.
Default-bag errors are flat (`errors.email`); a named bag is nested (`errors.createUser.email`).

For infinite scroll, `new AssertableInertia(page).HasScroll("posts")` checks for scroll metadata; the overload with current and next page values checks those too.

`await page.LoadNextPageAsync(client, "posts")` and `LoadPreviousPageAsync` replay a partial request with the metadata's page name and the correct merge intent.

Error pages: non-2xx Inertia responses are parsed too; `.Status(404)` asserts the HTTP status alongside `.Component("Error").Where("status", 404)`.

Live props: `page.LiveProps` holds the `liveProps` metadata, and `HasLive("order")` or
`HasLive("order", "private:orders.1", "OrderUpdated")` (channel as `"{type}:{name}"`) assert it.

Prop metadata and history: `HasMerge`, `HasPrepend`, `HasDeepMerge`, `HasMatchOn`, `HasOnce`, `HasRescued`, `EncryptsHistory()`,
`ClearsHistory()`.

Responses: `AssertRedirect("/users")`, `AssertInertiaLocation(url)`, and `await response.FollowRedirectAsync(client)` (the client's
Inertia GET to the `Location`, with the original `X-Inertia-Version`). Use a client with `AllowAutoRedirect = false`.

Live publishes: register `new LiveRecorder()` as the `IInertiaLiveBroadcaster` and call `AssertPublished("private:orders.1",
"OrderShipped")`; `FakeBackplane.AssertPublished` reads its wire bytes the same way.

Server head tags (`Render(...).WithHead(...)`): `HasHead("title", "Users - App")` or `HasHead("description")`, keyed like the
tags' `data-inertia` attribute (`title`, a meta name or property, a link rel).

Routes sent as props in the client's `{ url, method }` shape (what the generated `routes.ts` functions return):
`WhereRoute("actions.delete", "/users/1", "delete")`; the method defaults to `get` and is compared ignoring case.

## Test host recipe

With `WebApplicationFactory<Program>`, pin the asset version so requests need no first visit to learn it, and turn SSR off so tests
need no Node server:

```csharp
builder.ConfigureTestServices(services => services.PostConfigure<InertiaOptions>(o =>
{
    o.Version = "test";              // then client.InertiaGetAsync(url, version: "test")
    o.Ssr.Mode = SsrMode.Disabled;
}));
```

For form posts, read the XSRF token from a page response with `GetXsrfToken()` and send it with `WithXsrfToken()` (above); a
cookie-keeping client (`factory.CreateClient(new() { AllowAutoRedirect = false, HandleCookies = true })`) holds the antiforgery
cookie and the sign-in cookie between requests.

Nested scopes fail on properties you did not assert unless you call `Etc()`. Call `Interacted()` to enforce the same at the root.

[Testing guide](https://inertia-dotnet.temtem.dev/docs/testing)

### Check payload sizes and reuse once props

```csharp
var page = await response.AssertInertiaAsync(p => p.PageJsonAtMost(32 * 1024)
    .PropJsonAtMost("navigation", 8 * 1024));
using var next = await page.VisitWithOncePropsAsync(client, "/other-page");
```

The budget measures the original UTF-8 JSON, excluding the HTML shell, SSR markup and compression. The once-prop helper sends the page version and keys whose values the page actually received and still holds; pass a `TimeProvider` to test expiry. Use the same cookie-enabled client.

### Budget a visit including deferred groups

For the samples' Users page, check the combined cost of loading the list and fetching the deferred stats:

```csharp
using var response = await client.InertiaGetAsync("/users");
var page = await response.GetInertiaPageAsync();
var visit = await page.MeasureVisitAsync(client);
visit.PageJsonAtMost(64 * 1024).PropJsonAtMost("users", 32 * 1024);
```

`MeasureVisitAsync` counts the existing page, then sends one partial request per deferred group in sequence. `visit.Responses` lists each response's JSON bytes, top-level prop sizes and `RepeatedProps` (same name and byte-identical value seen earlier). The combined budget counts every delivery. Optional `queries` and `loaders` callbacks can read and reset test counters after each response; they receive `null` for the first page and the group name thereafter.

### Check private responses, sign-out and offline writes

```csharp
await account.AssertInertiaAsync(p => p.NoStore().EncryptsHistory());
recorder.AssertDisconnectRequested("tenant:42");
receipt.AssertOfflineReceipt(operationId);
```

`LiveRecorder` tracks disconnect requests until `Clear()`. Verify actual delivery with a second connected host. The offline assertion requires 200 or 204, a single matching `X-Operation-Id` and `no-store`. Replay the command after a lost response and check that the store applied it once. Change authorization before replay and verify that no private snapshot is returned.

### Test live form validation

Use the existing antiforgery setup, then mark the request with `WithPrecognition("items.0.email")`. Omit field names to validate the whole form. Use `response.AssertSuccessfulPrecognition()` for a 204 with the Precognition headers, or `await response.AssertPrecognitionErrorAsync("items.0.email")` for a validation error. Assert separately that the submit handler made no changes.

Use `ReloadQueryAsync(client, () => new StringContent(json, Encoding.UTF8, "application/json"), "orders")` to send a fresh filter body. `ReloadHeldAsync(client, "rows")` returns the wire page for byte assertions and the reconstructed page for assertions and the next reload.

## Endpoint policies

After mapping the routes, inspect the final metadata. This includes route group conventions and MVC attributes.

```csharp
var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints);
var profile = endpoints.OfType<RouteEndpoint>().Single(e => e.RoutePattern.RawText == "/account/profile");
profile.AssertInertiaPolicy(sensitive: true, ssr: SsrMode.Disabled);
```

This example requires both `WithInertiaSensitive()` and an explicit `WithInertiaSsr(SsrMode.Disabled)` or the corresponding attributes. The assertion also reports output cache policies on sensitive or no-store endpoints. Check authorization and result overrides with HTTP tests. Visit with two identities, including partial reloads and version conflicts, and verify that the private response sends no-store and makes no renderer call when SSR is disabled.
