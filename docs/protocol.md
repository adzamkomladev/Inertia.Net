# Inertia v3 protocol: implementation reference for Inertia.Net

This is the reference that Inertia.Net follows. It was compiled from:
- the Inertia v3 docs (https://inertiajs.com/docs/v3/core-concepts/the-protocol);
- the `inertiajs/inertia@3.x` client source (`packages/core/src/{types,request,requestParams,response,json,domUtils,ssrUtils,server,live,liveChannel,socketId}.ts`);
- the reference server adapter `inertiajs/inertia-laravel@3.x` (`src/PropsResolver.php`, `Middleware.php`, `Response.php`, `ResponseFactory.php`, `HasLiveUpdates.php`, `LiveProp.php`, `Ssr/HttpGateway.php`, `Testing/AssertableInertia.php`).

When this document and the Laravel adapter disagree, Laravel wins. The exceptions are the deliberate deviations listed at the end.

The [client release used by the samples](https://github.com/inertiajs/inertia/releases/tag/v3.12.0) is **3.12.0**. Live props require 3.11.0 or later. The [conformance map](adapter-conformance.md) records the source revisions used for comparison. The .NET adapter has its own package version.

## 1. Page object

| JSON name | Type | When it is emitted |
|---|---|---|
| `component` | string | always |
| `props` | object | always. Always contains `errors` (defaults to `{}`) |
| `url` | string | always. Path + query relative to host, keeping PathBase and the trailing slash |
| `version` | string | always. `""` when no version is set |
| `sharedProps` | string[] | top-level keys of the shared props, only when non-empty (option `ExposeSharedPropKeys`, default on). `errors` is always shared, so with the option on it is always emitted and lists at least `"errors"` (as in Laravel, whose middleware shares `errors`) |
| `mergeProps` | string[] | dot paths, only when non-empty |
| `prependProps` | string[] | only when non-empty |
| `deepMergeProps` | string[] | only when non-empty |
| `matchPropsOn` | string[] | `"path.field"`, only when non-empty |
| `deferredProps` | `{group: string[]}` | only when non-empty |
| `rescuedProps` | string[] | only when non-empty |
| `scrollProps` | `{path: {pageName, previousPage, nextPage, currentPage, reset}}` | only when non-empty. Page values are int, string or null; for example `nextPage` can be an encoded cursor string such as `"eyJ..."` |
| `onceProps` | `{key: {prop: path, expiresAt: msEpoch or null}}` | only when non-empty |
| `liveProps` | `{path: {listeners: [{channel: {name, type}, events: string[]}], throttle?: int}}` | only when non-empty. `type` is `public`, `private`, `presence` or `encrypted-private`; names are unprefixed; `throttle` (ms) only when set. A partial response carries entries only for the props it includes, and the client merges them over its current set |
| `preserveBigIntegers` | `true` | only when true |
| `clearHistory` | `true` | only when true (v3 omits false) |
| `encryptHistory` | `true` | only when true |
| `flash` | object | only when there is flash data |
| `preserveFragment` | `true` | only when true |

**Key order.** Laravel emits keys in this order: component, props, url, version, sharedProps, mergeProps, prependProps, deepMergeProps, matchPropsOn, deferredProps, rescuedProps, scrollProps, onceProps, liveProps, preserveBigIntegers, clearHistory, encryptHistory, flash, preserveFragment.

**BigInt.** When `preserveBigIntegers` is on, any integer with `|n| > 9007199254740991` is emitted as `{"$bigint":"<digits>"}`.

## 2. Request headers

All list headers are comma-separated. Parse them as: split on `,`, trim, drop empty entries. **A missing or empty header means null**, which means "no filter" and is not the same as an empty list.

| Header | Meaning |
|---|---|
| `X-Inertia: true` | Inertia XHR request |
| `X-Inertia-Version` | Client version. Absent means `""` |
| `X-Inertia-Partial-Component` | A request is partial **only if this equals the component being rendered**. It does not require `X-Inertia` |
| `X-Inertia-Partial-Data` | `only` list |
| `X-Inertia-Partial-Except` | `except` list |
| `X-Inertia-Reset` | `reset` list (defaults to `[]`) |
| `X-Inertia-Error-Bag` | Error bag name |
| `X-Inertia-Except-Once-Props` | Once keys the client already has (defaults to `[]`) |
| `X-Inertia-Infinite-Scroll-Merge-Intent` | `prepend` means prepend; anything else means append |
| `Purpose: prefetch` | Prefetch request |
| `X-Socket-Id` | Socket id of the client's live-props transport. Optional and untrusted: only used to leave that connection out of a broadcast. Ignored when longer than 64 characters or when it contains anything but ASCII letters, digits, `-`, `_`, `.` and `:` |
| `X-XSRF-TOKEN` | Client sends this from the `XSRF-TOKEN` cookie |

## 3. Responses and middleware flow

- `Vary: X-Inertia` goes on **every** response that passes through the middleware. A rendered page and the version-mismatch `409` also vary on `X-Inertia-Version`, `X-Inertia-Partial-Component`, `X-Inertia-Partial-Data`, `X-Inertia-Partial-Except`, `X-Inertia-Reset`, `X-Inertia-Except-Once-Props`, `X-Inertia-Error-Bag`, `X-Inertia-Infinite-Scroll-Merge-Intent` and `Purpose`, the headers that select their status, props or metadata, so a shared cache cannot serve a full visit's page to a partial reload (or the reverse). Existing `Vary` values are kept (case-insensitive), and `Vary: *` is left alone. Personalization (cookies, authorization) is the application's to express with `Cache-Control`.
- A JSON page response normally has status 200, `Content-Type: application/json`, and `X-Inertia: true`. Error pages are ordinary pages with a non-200 status; `AddInertiaErrorPages()` can render them for routing failures and unhandled exceptions.
- An HTML page response is the root template with the page embedded (§5).

The middleware runs in this order:
1. **Inertia GET with a version mismatch.** If `X-Inertia-Version` (absent = `""`) differs from the current version, respond `409` with `X-Inertia-Location: <request path and query>` (deliberate deviation 14) and `X-Inertia-Version: <current>`, and keep the flash/state. With `AnswerReloadsFromOldVersions`, a partial reload runs instead (deliberate deviation 21). This check runs **before** the handler (deliberate deviation 1). Non-GET requests never get the version 409.
2. Run the handler.
3. If the request is not an Inertia request, return the response unchanged.
4. If the status is 200 and the body is empty, redirect back (same-host Referer, falling back to the validated previous-URL cookie when `State.RememberPreviousUrl` is on, then the app root `PathBase/`).
5. If the status is 302 and the method is PUT, PATCH, DELETE or QUERY, change it to 303.
6. If the response is a redirect to another origin (an absolute or protocol-relative http(s) URL whose scheme, host or port differs from the request's), and the request is not a prefetch, replace it with `409` and `X-Inertia-Location: <Location>` (empty body), unless `ConvertExternalRedirects` is off (deliberate deviation 12).
7. Otherwise, if the response is a redirect, its `Location` contains `#`, and the request is not a prefetch, replace it with `409` and `X-Inertia-Redirect: <Location>` (empty body). Both the prefetch and navigation variants of redirects eligible for conversion, and Inertia redirects that produce flash or other state, vary on `Purpose`.

"Redirect" means status 301, 302, 303, 307 or 308 (Symfony's `isRedirect()`, without 201). When the response is a redirect, or a `409` carrying `X-Inertia-Location`/`X-Inertia-Redirect`, the flash/errors/history flags (set during this request **or** restored and not rendered yet) are saved to the state store; any other response consumes the loaded state (§7).

`Inertia.Location(url)` returns, for an Inertia request, `409` with `X-Inertia-Location: url` and an empty body. For any other request it returns `302 Location: url`.

**CSRF** is an adapter feature, not part of the protocol. The client sends the `XSRF-TOKEN` cookie back as `X-XSRF-TOKEN` on every request.
`UseInertiaAntiforgery()` issues that cookie on page loads and validates every unsafe request (JSON or form body), answering a missing or
invalid token with `419` like Laravel's `VerifyCsrfToken`; endpoints opt out with antiforgery metadata (`DisableAntiforgery()`).

### Sensitive endpoints

`WithInertiaSensitive()` or `[InertiaSensitive]` forces `encryptHistory: true` and `Cache-Control: no-store`. With `UseInertia` after routing this includes redirects and version conflicts. A re-executed error page on the same request retains the policy. A sensitive visit skips the previous-URL write and DevTools capture. Pending flash, validation errors and `clearHistory` still follow the normal visit rules.

The policy takes precedence over endpoint output policies, render-cache durations and prop recipes. Treat once props as ordinary props with their original loading mode. Ignore `X-Inertia-Except-Once-Props` and `X-Inertia-Held-Props`, omit `onceProps` and `X-Inertia-Prop-Tags` and send requested rows in full. Keep partial filtering and deferred groups, with no early fetch. Internal prewarms stop before the handler. SSR mode stays independent. The built-in gateway omits renderer diagnostics on failure and skips the raw failure callback. No new client support is required.

## 4. Prop resolution: the PropsResolver algorithm (port of Laravel 3.x)

```
ctor:
  isPartial  = header[Partial-Component] == component
  isInertia  = header[X-Inertia] present/truthy
  only       = parseList(Partial-Data)     // null if absent/empty
  except     = parseList(Partial-Except)
  reset      = parseList(Reset) ?? []
  loadedOnce = parseList(Except-Once-Props) ?? []

resolve(shared, props):
  sharedPropKeys = top-level keys of shared (first segment of dotted keys)
  all = shared overlaid with props            // page props override shared at the top level
  all = unpackDotProps(all)                   // top-level "a.b" keys become nested objects; lazy parents stay lazy (deviation 7)
  return (resolveProps(all, "", false), metadata)

resolveProps(props, prefix, parentWasResolved):
  for (key, prop) in props (insertion order):
    path = prefix ? prefix + "." + key : key
    if isPartial and prop is not Always and not parentWasResolved:
        if only != null and not matchesOnly(path) and not leadsToOnly(path): skip
        if except != null and matchesExcept(path): skip            // except beats only
    if prop is live: collectLive(path, prop, parentWasResolved)  // before the loader runs (deviation 13)
    if not isPartial and excludeFromInitialResponse(prop, path): skip
    value = resolveValue(prop, path)
    if path in rescuedProps: skip
    if value is a different prop type than prop:                  // a loader returned a prop: unwrap once
        prop = value
        if not isPartial and excludeFromInitialResponse(prop, path): skip
        value = resolveValue(prop, path)
    collectMetadata(prop, path)
    result[key] = value is a literal object (dictionary)
        ? resolveProps(value, path, parentWasResolved or prop was not a literal object)
        : value

matchesOnly(p)   = any o in only:   p == o or p.StartsWith(o + ".")
leadsToOnly(p)   = any o in only:   o.StartsWith(p + ".")
matchesExcept(p) = any e in except: p == e or p.StartsWith(e + ".")

excludeFromInitialResponse(prop, path):
  if prop is Optional/Defer (IgnoreFirstLoad):
     if prop is deferred and not wasAlreadyLoadedByClient(prop, path):
         deferredProps[prop.group].append(path)
     if prop merges: collectMergeable(path, prop)
     if prop is once: collectOnce(path, prop)
     return true
  if prop is deferred (e.g. Scroll(...).Defer()):
     deferredProps[group].append(path)
     if prop merges: collectMergeable(path, prop)
     return true
  if isInertia and wasAlreadyLoadedByClient(prop, path):
     collectOnce(path, prop)
     return true
  return false

wasAlreadyLoadedByClient(prop, path) =
  prop is once and not fresh and (prop.key ?? path) in loadedOnce

resolveValue(v, path):
  if v is Scroll: configureMergeIntent(request)   // prepend intent → prepend(wrapper), else append(wrapper)
  try: invoke the loader / unwrap the value
  catch e: if not rescue: throw
           log e; rescuedProps.append(path); return null

collectMetadata(prop, path):
  if prop merges: collectMergeable(path, prop)
  if prop is Scroll: scrollProps[path] = metadata + {reset: path in reset}
  if prop is once: collectOnce(path, prop)

collectMergeable(path, prop):
  if path in reset: return
  if isPartial and not isIncludedInPartialMetadata(path): return
  if deep:                   deepMergeProps.append(path)
  elif append at root:       mergeProps.append(path)        // "at root" = no append/prepend paths
  elif prepend at root:      prependProps.append(path)
  else: for p in appendPaths:  mergeProps.append(path + "." + p)
        for p in prependPaths: prependProps.append(path + "." + p)
  for s in matchOn: matchPropsOn.append(path + "." + s)

collectLive(path, prop, parentWasResolved):
  if isPartial and not (prop is Always or parentWasResolved) and not isIncludedInPartialMetadata(path): return
  liveProps[path] = {listeners: prop.listeners grouped by "{type}:{name}" in declaration order, events unique per channel,
                     throttle: prop.throttle if set}

collectOnce(path, prop):
  if isPartial and not isIncludedInPartialMetadata(path): return
  onceProps[prop.key ?? path] = {prop: path, expiresAt: deadline ?? (ttl ? now + ttl (ms) : null)}

isIncludedInPartialMetadata(p) = (only == null or matchesOnly(p)) and (except == null or not matchesExcept(p))
```

**Prop kinds and their flags:**

| Kind | Flags |
|---|---|
| Regular value / lazy `Prop(loader)` | eager; the loader runs only if the prop is included |
| `Always(v)` | bypasses only/except |
| `Optional(loader)` | IgnoreFirstLoad; can be once |
| `Defer(loader, group = "default")` | IgnoreFirstLoad + deferred; can be merge, once, rescue |
| `Merge(v)` / `DeepMerge(v)` | merge = true; can be once. `Append(path?, matchOn?)`, `Prepend(path?, matchOn?)`, `MatchOn(...)` |
| `Once(loader)` | once = true. `As(key)`, `Until(ttl)`, `ExpiresAt(deadline)`, `Fresh()` |
| `Scroll(v, wrapper = "data", metadata)` | merge = true; not deferred unless `.Defer()`; the merge path is `"{path}.{wrapper}"` |
| `Live(event)` / `.Live(channel, events...)` | live = true; any non-merge prop (merge, deep-merge and scroll throw). Repeatable. `Throttle(window)` |

**Semantics worth remembering:**

`Page<T>` and `CursorPage<T>` are pagination helpers over `Scroll`, not additional prop kinds. A capped count (`ToCappedPageAsync`) writes `totalIsLowerBound: true` next to `total` when counting stopped at the limit, with `lastPage: null`; the member is left out otherwise, so uncapped pages serialize as before.

- Partial reloads skip initial-load exclusion entirely. Once props are re-sent on a partial reload even if the client already has them.
- `deferredProps` is only produced on non-partial renders.
- Nested filtering only applies inside **literal** objects (`InertiaProps`/dictionaries). The children of a value produced by a loader are not filtered.
- `errors` is shared as an Always prop.
- **Whole-array reloads (deviation 11):** selecting any array descendant selects the entire array, all sibling data and nested loaders. A descendant `except` excludes the array unless `Always` wins. Merge/once metadata uses the same effective selection. Omitted or rescued direct elements write `null` placeholders.
- **Typed dictionaries** (`Dictionary<TKey, TValue>` and other `IDictionary` types) whose value type can hold props are walked like objects. Keys are written as System.Text.Json writes them (string keys through `DictionaryKeyPolicy`; other keys through the serializer's dictionary key converter) and are path segments for partial reloads (`rows.someKey.extra`).
- Manual typed traversal preserves registered System.Text.Json polymorphism, discriminator and unknown-derived-type rules, ignore/default rules, number handling and serialization callbacks. Each traversed object's callbacks run once. Ordinary DTOs retain the serializer fast path and source-generated metadata.
- With big-integer preservation enabled, DOM integer text is parsed exactly and unsafe integers use `$bigint` markers, including flash and restored state.

### Broadcast payload

Live props are refreshed by events a server broadcasts on a channel. The transport (SignalR, Pusher, Echo, Action Cable) is not part
of the protocol; the payload is:

```json
{ "__inertia": { "event": "OrderUpdated", "props": { "order": { "id": 1, "status": "shipped" } } } }
```

- `__inertia.event` is the event name the page's `liveProps` listeners match. Laravel's `broadcastProps()` leaves it out because
  Echo routes by the broadcast's own event name; channel transports (Action Cable, SignalR) route by this key, so Inertia.Net always
  writes it.
- `props` is optional and keyed by dot path (`"auth.user"` stays a flat key). A listed prop's value is applied without a request; a
  live prop with no value is reloaded with a partial reload. Values are serialized with the page serializer options.
- Sibling keys beside `__inertia` are allowed and reach the client's cancelable `live` event untouched.
- How the SignalR transport carries it (groups, hub methods, the socket id) is in the
  [`Inertia.Net.Live.SignalR` README](../src/Inertia.Net.Live.SignalR/README.md#how-it-maps).
- **Every subscriber of the channel receives the same values.** Only publish values that every client allowed on the channel may see.
- `X-Socket-Id` lets the publisher leave its own connection out (`toOthers`).

### Live backplane wire format

Not part of the Inertia protocol: how Inertia.Net instances carry a published message to each other through a backplane
(`IInertiaLiveBackplane`; Redis pub/sub or PostgreSQL `NOTIFY`). `LiveWire` writes and reads it. Version 1 is one UTF-8 JSON object:

```json
{"v":1,"from":"9f2c…","event":"OrderUpdated","channel":"private:orders.1","except":"sock-1","payload":{"__inertia":{"event":"OrderUpdated"}}}
```

- `v` is `1`. A message with another version, a missing or wrong-typed member, an unknown channel type, a payload without
  `__inertia` (or whose `__inertia.event` differs from `event`, or whose `props` is not an object), trailing data, or more than 1 MiB is dropped and counted as `inertia.live.backplane.errors` (`error.type=malformed`).
  Unknown members are ignored, so later versions can add some.
- `from` is a diagnostic id of at most 64 characters: the publishing instance's random id, or a unique id per transactional
  publish (so PostgreSQL does not fold identical notifications). Every instance, the publisher included, delivers every message it
  receives, so all instances follow the store's order.
- `channel` is `type:name` (`public`, `private`, `presence`, `encrypted-private`). `except` is the excluded socket id, if any.
- `payload` is the broadcast payload above, written byte for byte.
- A message still over the store's limit once its values are removed fails the publish.
- `ref` (PostgreSQL only) replaces a message too large for `NOTIFY`: the payload holds no values and `ref` is the row id in the
  large-message table. The receiver reads the row; when the row is gone, it delivers the message without values.

**Gaps.** Pub/sub and `NOTIFY` keep no history. When a backplane's subscription drops, it reports a gap, and every local
transport resyncs: SSE closes every stream and SignalR aborts every connection. The clients reconnect and reload their live
props, so a missed event costs one reload instead of a stale page. Before closing, each SSE stream sends a `ping` event with a
random `retry:` field of 1,000 to 10,000 ms, so `EventSource` clients spread their reconnects over several seconds.

## 5. Initial HTML (v3)

```html
<script data-page="app" type="application/json">{page json}</script><div id="app"></div>
```

- The JSON is **not** HTML-entity encoded.
- The guarantee below also holds when the application configures a relaxed encoder (`UnsafeRelaxedJsonEscaping`): declared property names, which System.Text.Json pre-encodes with the options encoder, then use the HTML-safe encoder too.
- `<`, `>`, `&` and `/` are escaped as `\u003C`, `\u003E`, `\u0026` and `\u002F`, so `</script>` cannot appear. With `CompactHtmlPageJson` only `<` is escaped (after the page is written, so also inside raw values); other characters keep JSON's own escapes, as in a JSON response (deliberate deviation 18).
- The root id `app` is configurable. The `data-page` value equals the id.

**With SSR,** the SSR `body` already contains the script element plus `<div data-server-rendered="true" id="app">…</div>`. Echo it verbatim and do not emit a second script. The SSR `head` (`string[]`) is joined with `"\n"` and output wherever the `@inertiaHead` token appears.

**Server head tags** (`WithHead`, `HttpContext.Inertia().Head`) are an ordinary shared prop, `head` by default (`string[]` of HTML tags, each with a `data-inertia` key), which the v3 client reads with `serverHead: true`. It is always included (like `Always`), also on partial reloads. Without SSR the same tags are joined with `"\n"` and written at `@inertiaHead`; with SSR the SSR `head` is written instead (the client renders it from the prop).

## 6. Validation errors

- `props.errors` is always present.
- Numeric collection indices use dotted client paths (`Items[0].Email` → `items.0.email`); dictionary keys retain their spelling. Naming policies apply to member segments: Minimal API and MVC use the page serializer, while FastEndpoints uses its binding serializer. Duplicate normalized keys combine messages. Precognition validate-only matching uses the same index normalization. When the request schema and CLR member metadata are available, including built-in .NET 10 generated metadata under Native AOT, `[JsonPropertyName]` aliases are applied. Without an unambiguous request schema, or when a custom resolver omits member metadata, callers must supply client JSON names for aliases; the naming policy still applies to other member segments.
- Within each bag, a field maps to its first message, or to all messages when `WithAllErrors` is on.
- `errors` is chosen as follows:
  - no errors stored → `{}`;
  - a `default` bag exists and the `X-Inertia-Error-Bag` header is present → `{ <headerValue>: defaultBagErrors }`;
  - a `default` bag exists and there is no header → the default bag's errors, flattened;
  - otherwise → `{ bag: errors, ... }`.
- The flow: validation fails, the server redirects back (303 for PUT/PATCH/DELETE/QUERY) with the errors stored in the state store, and the next GET renders them.
- A `useHttp` request (`X-Requested-With: XMLHttpRequest` without `X-Inertia`) is not a visit: the client reads errors only from a `422` JSON body. Such a request gets `422` with `{ "message": "<first message>[ (and N more error[s])]", "errors": { "<client key>": ["..."] } }` (all messages, the same keys as above, no bag, no `Precognition` headers) instead of the redirect. Laravel answers the same way, because the request expects JSON. Requests with neither header keep the framework's `400` validation problem.

## 7. Flash, clearHistory, preserveFragment

All three (and validation errors) are stored in the state store when a response redirects, and are carried through any number of further redirects until a response that is not a redirect consumes them (Laravel re-flashes its flash data on every redirect and keeps the history flags in the session until a page renders).

| Item | How it is set | When it is emitted |
|---|---|---|
| Flash | `Flash(key, value)` | consumed when the next page is rendered; emitted as `page.flash` only when non-empty |
| clearHistory | `ClearHistory()` | `clearHistory: true` on the next rendered page, then the flag is consumed |
| preserveFragment | the same mechanism | `preserveFragment: true` on the next rendered page |
| encryptHistory | global option, or per request | not persisted |

A background endpoint marked with `WithoutInertiaState()` or `[InertiaIgnoreState]` skips loading and persisting redirect state. Even a redirect from the marked endpoint cannot replace pending flash, form errors or history flags. The option only affects state storage. It preserves version negotiation, `Vary` and ordinary response handling. Use it for background routes that never participate in a form redirect.

The mapped SignalR and SSE endpoints skip loading pending page state, so negotiation and reconnects leave it for the next visit. The state is kept (not consumed) when the response is a version-mismatch 409. A prefetch (`Purpose: prefetch`) neither loads nor consumes it, even when the prefetch handler redirects with new state: the prefetched page renders without flash and with empty errors, so the visit that follows still gets them.

`ForgetFlashed(keys)` removes current or restored flash values before rendering or redirecting. An exact key wins over a dot path.
Nested removal copies the value rather than mutating the caller's object. Removing the last key omits `flash`; remaining values
keep their normal one-response lifetime. The DevTools read API bypasses state loading and consumption.

`Render(...).PreserveBigIntegers(bool)` overrides the global option for that response, including props and flash.

Previous-URL tracking ignores non-Inertia AJAX, prefetch and Precognition requests. Same-component partial reloads are
ignored by default; `State.RememberPartialReloads` opts them in when `State.RememberPreviousUrl` is enabled.

`HttpContext.Inertia().FlushShared()` clears configured and request shares for this request without mutating startup options.
Default/validation `errors` remain; subsequent `Share` calls add new request shares. Error pages include shared data by default;
`InertiaErrorPagesOptions.IncludeSharedProps = false` omits configured/request shares and shared head tags while retaining
validation errors and the error-page props.

`Inertia.BroadcastPropsAsync(context, props)` uses the prop resolver without partial or initial-load exclusions.
It returns a flat-keyed JSON object for `IInertiaLive.PublishAsync`, omits rescued values, and does not record a page.
It requires `AddInertia()`; ordinary value publishing remains usable in workers without it.

`Ssr.OnRenderFailed` receives typed diagnostics once after the final failed render attempt, before fallback or a Required-mode
exception. Policy skips use existing logs/metrics. Callback exceptions are logged without failing the response.

## 8. SSR

- **Production:** `POST {url}/render` (each of `Ssr.Urls`, default `http://127.0.0.1:13714`, or each managed instance) with the page JSON as a UTF-8 body. A 200 response is `{"head": string[], "body": string}`, or (deviation, for a server that skips `JSON.stringify`) the embedded engines' framing: 0x00, the head's UTF-8 length (u32, little endian), the head entries joined with `\n`, then the body.
- **Development** (Vite hot file present): `POST {viteDevUrl}/__inertia_ssr` with the same body.
- **Mode:** `Ssr.Mode` is `Disabled`, `Preferred` or `Required`. A response's `WithSsr(mode)` wins over `ExcludePaths`, which wins over the global mode, except that a global `Disabled` cannot be overridden. `Preferred` logs and falls back to client-side rendering on any failure; `Required` throws `InertiaSsrException` before the first byte of the response.
- **Order of checks:** mode, bundle presence (`BundlePath`, skipped while the dev server runs), page size (`MaxPageBytes`), server selection, render slot, HTTP call. Only the last two take time, and both count against `Ssr.Timeout`, the total render deadline; connection establishment is also bounded by `Ssr.ConnectTimeout` (default 5 s); request cancellation propagates and is never treated as a failure.
- **Failure:** the response is `500 {error, type, hint, browserApi?, stack?, sourceLocation?}`. Failures are classified: `connection`, `timeout`, `http` (a non-2xx without a structured error body), `response` (malformed or empty) and `unknown` are server failures; a structured error (`type`, else `render`) and `response-too-large` prove the server is up; `overloaded` (no slot in time) is neither. `circuit-open`, `not-ready`, `page-too-large` and `bundle-missing` skip the call. Logged error text is cut to 2 KB; skips are logged at most once per 30 s per reason.
- **Servers and circuits:** each server has a consecutive-failure circuit (`CircuitBreaker.FailureThreshold`, default 5; `BreakDuration`, default 10 s). Closed: renders go through. Open: renders skip the server until the break elapses. Half-open: exactly one render probes; success closes, a server failure reopens, an aborted or overloaded probe lets the next render probe. A render goes to a probe-ready server first, else the closed server with the fewest renders in flight (rotating ties). A refused connection (nothing was sent) is retried once on another server within the same deadline; nothing else is retried.
- **Render slots:** per server and app instance, `Concurrency.MaxActive` renders run (default 8; 0 = unlimited) and `MaxQueued` wait (default 32) up to `QueueTimeout` (default 250 ms), oldest first. A render without a slot is `overloaded`.
- **Background refresh:** response completion only enqueues stale prop/render refreshes on a bounded, host-cancelled worker (64 pending). SSR refresh copies reserve a slot before response completion and hold it until the work is released. A full queue drops and logs refreshes, releases claims and records `inertia.cache.refresh.dropped`. Prop loaders must use singleton dependencies or create their own scopes; request-scoped captures and `HttpContext` are unavailable.
- **Cache fills:** concurrent misses for a cached page share one fill per page JSON and app instance. Waiting counts against `Ssr.Timeout`; request cancellation cancels only that request. A failed or cancelled fill releases waiting requests to retry within their own deadlines.
- **Parsing:** the response is read (bounded, see Limits) into a pooled buffer; `head` strings and `body` are unescaped once into one pooled UTF-8 array and written to the HTML as-is; the array goes back to the pool after the root view is written. Malformed JSON, an unpaired surrogate escape or invalid UTF-8 is a `response` failure.
- **Health:** `GET {url}/health` returns 2xx when healthy. Inertia.Net uses it only for managed instances (readiness and liveness); the `AddInertiaSsr()` health check reports circuit and readiness state without calling the servers.
- **Limits:** responses are limited to `Ssr.MaxResponseBytes` (16 MiB by default), including errors and unknown lengths; oversize failures have type `response-too-large`. Pages over `Ssr.MaxPageBytes` (2 MiB) are not sent. The default SSR HTTP client follows no redirects, uses no proxy and keeps no cookies.
- **Managed processes:** `NodeProcess.Instances` processes on `127.0.0.1:{BasePort + i}`, each told its port in `INERTIA_SSR_PORT`. Occupied ports are rejected before spawning, and a restart whose port was taken backs off instead of waiting on the exited process. Readiness is accepted only while the owned child lives. Before an instance takes renders, the machine's non-loopback addresses are probed on its port; an instance that answers there is stopped and not restarted, unless `AllowNetworkExposure` (then a warning). A running instance is checked every `LivenessInterval`; after `LivenessFailureThreshold` failed checks it is killed and restarted with the exit backoff. An instance that becomes healthy again closes its circuit. Options are read once at startup. Shutdown cancels supervision and kills the owned process trees; no URL-based shutdown request is sent.
- **Shutdown:** any request to `{url}/shutdown` makes the v3 server call `process.exit()` (no response is sent).
- **Port:** the v3 server reads its port and host only from `createServer` options; `@inertiajs/vite` bakes them into the bundle (`ssr: { port, host }`, default `13714` / `0.0.0.0`). There is no CLI argument; an entry that passes `port: Number(process.env.INERTIA_SSR_PORT)` follows the app, which several managed instances require.

## 9. Vite

- **Manifest:** `{outDir}/.vite/manifest.json`, falling back to `{outDir}/manifest.json` (Vite ≤4).
- **Chunk fields:** `file`, `src`, `css[]`, `assets[]`, `isEntry`, `name`, `isDynamicEntry`, `imports[]`, `dynamicImports[]`.
- **Production tags for an entry:**
  1. `<link rel="stylesheet" href>` for the chunk's `css`, then recursively for each static import's `css`, de-duplicated.
  2. `<script type="module" src="/{base}/{file}">`.
  3. `<link rel="modulepreload" href>` for each static import's `file`, recursively and de-duplicated.
- **Prefetch** (`Vite.Prefetch`, off by default): after the tags, one inline script that, after the `load` event, appends `<link rel="prefetch" fetchpriority="low">` for the chunks reachable through the loaded chunks' `dynamicImports` (then their `imports`, `dynamicImports` and `css`, breadth first), minus the files already emitted, `PrefetchConcurrency` at a time (`Aggressive`: all at once). Laravel's `Vite::useWaterfallPrefetching()` and `useAggressivePrefetching()`.
- **Selective prefetch** (`Vite.PrefetchEntries`): when set, include only matching reachable manifest keys and their static imports and CSS. Other dynamic imports are left on demand. An empty list emits no prefetch script.
- **CSP nonce** (`CspNonce`): every `<script>`, `<link rel="stylesheet">` and `<link rel="modulepreload">` above, the React refresh preamble, the prefetch script (and its links) and the page `<script data-page>` carry `nonce="..."`.
- **Development** (hot file contains the dev server origin): emit the React refresh preamble (React only, `@viteReactRefresh`), then `<script type="module" src="{origin}/@vite/client">`, then `<script type="module" src="{origin}/{entry}">`.

The React refresh preamble is:

```html
<script type="module">import RefreshRuntime from '{origin}/@react-refresh';RefreshRuntime.injectIntoGlobalHook(window);window.$RefreshReg$ = () => {};window.$RefreshSig$ = () => (type) => type;window.__vite_plugin_react_preamble_installed__ = true;</script>
```

## Mounts

Named mounts (`AddInertia(name, ...)` with `UseInertia(name)`) are adapter configuration, not a protocol change: each mount
runs this protocol unchanged with its own options, asset version and state cookie.

## Deliberate deviations from Laravel

1. **The version 409 check runs before the handler**, so no work is wasted rendering a page that will be discarded.
2. **Scroll props:** `configureMergeIntent` runs before metadata is collected for a deferred Scroll prop, so a deferred scroll reports `"posts.data"` rather than root `"posts"`. Laravel 3.x has a quirk here.
3. **Redirect back** uses the `Referer` header only when it has the request's own host and port (no open redirect), falling back to `~/` (the app root, `PathBase` included) or the given fallback. On an HTTPS request an `http` Referer is upgraded to `https`. Laravel uses any `Referer`, then the session's previous URL.
4. **Flash, errors and history flags** go through a Data-Protection-encrypted cookie by default (AOT-safe; no Session/TempData requirement).
5. **Validation errors survive chained redirects** like flash data does. Laravel re-flashes only its Inertia flash data, so its `errors` are lost when the redirect target redirects again.
6. **Typed objects given directly are literal objects.** A POCO with `InertiaProp` members passed as a prop (not returned by a loader) keeps partial-reload filtering for its members, like an `InertiaProps` dictionary. Laravel resolves `JsonSerializable`/`Arrayable` objects first, so their children bypass the filter. The client deep-merges nested partial responses, so the result on the page is the same.
7. **Lazy values at dot keys stay lazy.** `"auth.user" = Prop(...)` is unpacked as a prop and only resolved when included; Laravel calls closures at dot keys while unpacking. A plain lazy prop with dot keys below it (`"auth" = Prop(...)` next to `"auth.user"`) stays lazy too: it is resolved only when its path is part of the response, then the dot keys are applied to a copy of its value in their original order, giving the object Laravel's `ensurePathIsTraversable` builds. A partial reload that leaves it out never runs its loader; Laravel resolves it on every request. Cached lazy parents keep their cache behavior and overlay dot keys on a copy of the cached JSON; live parents keep their listeners.
8. **Supersets of Laravel's prop flags.** Any prop can be `Once()`, `Rescue()`d, merged or deferred (Laravel limits e.g. rescue to `DeferProp`), and list headers are trimmed (`"a, b"` works; Laravel does not trim).
9. **SSR returning an empty body falls back to client rendering.** Laravel echoes the empty body.
10. **The Vite hot file is only read in Development** (or use `Vite.DevServerUrl`), so a stale `hot` file deployed to production cannot point pages at a dev server. Laravel reads it in any environment.
11. **Array descendant reloads return complete arrays.** The client replaces arrays on ordinary partial merges, so fragments can lose sibling fields or move an element to another index. Selecting a descendant loads the whole array; excluding a descendant excludes the whole array, preserving `Always` precedence. Use keyed objects for independent updates.
12. **Redirects to another origin become a full visit** (`409` + `X-Inertia-Location`), as in inertia-rails 3.23 (`convert_external_redirects`). Laravel lets the XHR follow them, which the browser blocks without CORS. Prefetches are left alone. `ConvertExternalRedirects = false` restores Laravel's behavior.
13. **Rescued live props keep their listeners on partial renders.** Live metadata is collected when the inclusion decision is made, before the loader runs, on full and partial renders alike. Laravel collects it in `excludeFromInitialResponse()` and `collectMetadata()`, and skips the latter for a rescued prop, so on a partial reload a rescued live prop loses its entry. Here it stays subscribed and the next event fetches it again.
14. **The version `409` sends a relative `X-Inertia-Location`** (`PathBase` + path + query), which the client resolves against the page's own origin. Laravel sends `fullUrl()`, which reflects the request's Host and the scheme the server saw: wrong behind a TLS-terminating proxy without forwarded headers. A path that starts with `//` keeps the absolute form, because a client would read it as another host.
15. **`Location(url)` accepts only relative and `http(s)` URLs** and throws `ArgumentException` otherwise, because the client assigns the URL to `window.location` and a `javascript:` or `data:` URL would run script. The scheme is read as a browser does (tabs, newlines and leading spaces are ignored).
16. **Partial-reload header lists are capped at 256 entries.** `X-Inertia-Partial-Data`, `X-Inertia-Partial-Except`, `X-Inertia-Reset` and `X-Inertia-Except-Once-Props` with more entries are ignored: an oversized `X-Inertia-Partial-Data` matches no prop (treating it as absent would resolve optional and deferred props too), and the other lists count as absent. `Precognition-Validate-Only` with more than 256 entries is ignored too: every field is validated and every error returned.
17. **A managed SSR process is ready only after it prints `Inertia SSR server started.`** (`SsrNodeProcessOptions.ReadyOutput`, `null` turns it off); an answer on `/health` alone is not trusted, since another local user could own the port.
18. **With `CompactHtmlPageJson`, the initial page JSON escapes only `<`.** Laravel's `json_encode` escapes `/` as `\/`; escaping `<` is enough to keep the script element closed, and quotes, `&`, `'` and `/` then cost 1–2 bytes instead of 6.
19. **Dot keys under `errors` keep `errors` an Always prop.** A page prop or share such as `"errors.field"` is set on a copy of the errors object, so validation errors are kept and a partial reload still sends `errors` (§6). Laravel's `ensurePathIsTraversable` replaces the `AlwaysProp` with a plain array, which drops the validation errors and leaves `errors` out of a partial reload.
20. **Pages send `Cache-Control: no-cache, private` unless the response sets its own** (`DefaultCacheControl`), as Laravel does. Pages the output cache may store are left alone.
21. **Partial reloads from an old asset version can be answered** (`AnswerReloadsFromOldVersions`, off by default). The client ignores a version `409` for async requests, so a page opened before a deploy stops updating. With the option, an Inertia GET that names a partial component, carries one non-empty `X-Inertia-Version` and is not a prefetch runs its handler. The page object repeats the client's version. When the rendered component is not the partial component, the `409` is sent before any prop resolves. These responses are never read from or written to the output cache.
22. **`SkipUnchanged()` and `SendChangedRows()` extend partial reloads with two headers.** They only apply when the request carries `X-Inertia-Held-Props`, which the `inertia-props.ts` client file sends: `none`, or `name=tag` entries separated by commas. At most 64 entries are processed, including duplicates. An oversized request header disables reuse. Each direction has a 4096-byte budget, and values without room for a response tag are sent whole. The response answers with `X-Inertia-Prop-Tags` and varies on `X-Inertia-Held-Props`. `name=tag` with the prop missing from `props` means the held value is current; with the prop present, it is the new value; `name=tag:base` means `props[name]` is `{ "from": [start, count, ...], "rows": [...] }` relative to the value tagged `base`, where each pair copies `count` old rows from `start`, or takes the next `count` of `rows` when `start` is `-1`. A tag is the first 12 bytes of the SHA-256 of the prop's JSON, base64url. The client file rebuilds the complete page object before Inertia sees it, from the values the request named, so responses may arrive in any order. Only whole, top-level, plain-data props take part, never merge props, `preserveBigIntegers` pages or output-cached responses.
23. **`FetchDeferredPropsEarly` writes an inline script that sends the deferred requests** with the headers the client would use, and keeps the responses in `window.__inertiaEarly` for the same client file. Off by default. `AllowEarlyFetch` may exclude groups before dispatch. The helper requires `reuseEarly: true` and matches same-origin GET requests, component, version, selectors, once exclusions and headers. Redirects, unknown variants or invalid responses use the normal client. Custom request hooks require disabling speculation. A failed held reconstruction can retry once on a GET without negotiation.
