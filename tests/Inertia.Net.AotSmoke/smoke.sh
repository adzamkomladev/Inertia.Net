#!/usr/bin/env bash
# Starts the published Inertia.Net.AotSmoke binary and checks the Inertia protocol over HTTP (curl + grep only).
# Usage: smoke.sh <path-to-binary>    Env: PORT (default 5199). Exits non-zero when any check fails.
set -uo pipefail

BIN=${1:?usage: smoke.sh <path-to-binary>}
PORT=${PORT:-5199}
BASE="http://127.0.0.1:$PORT"
T=$(mktemp -d)
JAR="$T/jar"
FAILURES=0

ASPNETCORE_URLS="$BASE" "$BIN" --Logging:LogLevel:Inertia.Net.Pagination=Debug >"$T/app.log" 2>&1 &
PID=$!
trap 'kill $PID 2>/dev/null; wait $PID 2>/dev/null; rm -rf "$T"' EXIT

for _ in $(seq 1 100); do
  curl -fs "$BASE/healthz" >/dev/null 2>&1 && break
  if ! kill -0 $PID 2>/dev/null; then echo "app exited during startup:"; cat "$T/app.log"; exit 1; fi
  sleep 0.1
done
curl -fs "$BASE/healthz" >/dev/null || { echo "app not ready:"; cat "$T/app.log"; exit 1; }

# req METHOD PATH [curl args...]: response headers in $T/h, body in $T/b, status in $STATUS.
req() {
  local method=$1 path=$2
  shift 2
  STATUS=$(curl -s -X "$method" -o "$T/b" -D "$T/h" -w '%{http_code}' -b "$JAR" -c "$JAR" "$@" "$BASE$path")
  CURRENT="$method $path"
}

inertia() { req "$@" -H 'X-Inertia: true' -H "X-Inertia-Version: $VERSION"; }

fail() { echo "FAIL [$CURRENT] $1"; FAILURES=$((FAILURES + 1)); }
status_is() { [ "$STATUS" = "$1" ] || fail "status $STATUS, expected $1"; }
header_is() { tr -d '\r' <"$T/h" | grep -qix "$1: $2" || fail "header '$1: $2' missing"; }
has() { grep -qF -- "$1" "$T/b" || fail "body lacks: $1"; }
lacks() { ! grep -qF -- "$1" "$T/b" || fail "body should not contain: $1"; }
req GET /manifest.webmanifest
status_is 200
has '"name":"AOT smoke"'
# Generate typed query options from the published binary, with JSON reflection disabled.
CURRENT="--inertia-types"
INERTIA_SMOKE_ROUTES_PATH="$T/routes.ts" ASPNETCORE_URLS="http://127.0.0.1:0" timeout 30s "$BIN" --inertia-types >"$T/routes.log" 2>&1 ||
  { cat "$T/routes.log"; fail "could not generate routes"; }
grep -qF "RouteQueries['typed.show']['get']" "$T/routes.ts" || fail "generated route lacks query options"
grep -qF 'preview?: boolean | null | undefined' "$T/routes.ts" || fail "generated query contract lacks preview"

# A rendered page varies on every header that selects its content (InertiaHeaders.PageVary).
PAGE_VARY='X-Inertia, X-Inertia-Version, X-Inertia-Partial-Component, X-Inertia-Partial-Data, X-Inertia-Partial-Except, X-Inertia-Reset, X-Inertia-Except-Once-Props, X-Inertia-Error-Bag, X-Inertia-Infinite-Scroll-Merge-Intent, Purpose'

# The first gzip visit fills a compressed entry; identity must have its own fill.
for _ in 1 2; do
  req GET /public-output/ --compressed -H 'Accept-Encoding: gzip' -H 'X-Inertia: true' -H 'X-Inertia-Version: admin-1'
  status_is 200
  header_is Content-Encoding gzip
  has '"visit":1'
done
req GET /public-output/ -H 'X-Inertia: true' -H 'X-Inertia-Version: admin-1'
status_is 200
has '"visit":2'

# 1. First visit: HTML with the page script, Vite tags and view data.
req GET /
status_is 200
header_is Vary "$PAGE_VARY"
has '<script data-page="app" type="application/json">'
has '<div id="app"></div>'
has '<link rel="stylesheet" href="/build/assets/app-1c9b6e2d.css">'
has '<link rel="stylesheet" href="/build/assets/vendor-55aa01ff.css">'
has '<script type="module" src="/build/assets/app-4f2a91c3.js"></script>'
has '<link rel="modulepreload" href="/build/assets/vendor-8d1e0b7a.js">'
has '<link rel="modulepreload" href="/build/assets/Home-829a.js">'
has '<title>Smoke &amp; Mirrors</title>'
has '"deferredProps":{"default":["stats"]}'
VERSION=$(sed -n 's/.*"version":"\([0-9a-f]*\)".*/\1/p' "$T/b")
[ ${#VERSION} -eq 32 ] || fail "expected a 32-char manifest hash version, got '$VERSION'"

inertia GET /parity
status_is 200
has '"preserveBigIntegers":true'
has '"id":{"$bigint":"9007199254740993"}'
has '"broadcast":{"stats.total":42,"once":1}'
lacks '"remove"'

# Error pages use the ordinary page writer under Native AOT, for JSON and HTML.
inertia GET /missing
status_is 404
header_is X-Inertia true
has '"component":"Error"'
has '"status":404'
has '"appName":"AotSmoke"'
req GET /missing -H 'Accept: text/html'
status_is 404
has '<script data-page="app" type="application/json">'
has '"status":404'
inertia GET /throw
status_is 500
header_is X-Inertia true
has '"status":500'

# 2. Inertia visit with typed POCO props: JSON, headers, $bigint, defer/once/merge metadata.
inertia GET /
status_is 200
header_is X-Inertia true
header_is Vary "$PAGE_VARY"
header_is Content-Type 'application/json; charset=utf-8'
has '"component":"Home"'
has '"token":"masked"'
has '"keepNull":null'
has '"DynamicValue":42'
lacks 'private-value'
has '"big":{"$bigint":"9007199254740993"}'
has '"plans":["free","pro"]'
has '"feed":[{"name":"item","value":1}]'
has '"mergeProps":["feed"]'
has '"onceProps":{"plans":{"prop":"plans","expiresAt":null}}'
has '"preserveBigIntegers":true'
lacks '"stats":'

# 3. InertiaProps page: deferred groups, scroll, once with TTL, always, optional, nested dictionaries, shared props.
inertia GET /serialization
status_is 200
has '"number":"42"'
has '"strict":42'
has '"value":"normalized"'
has '"item":{"$type":"derived","name":"visible"}'
has '"data":{"id":{"$bigint":"9007199254740993"}}'
lacks '"count":'
lacks '"enabled":'
lacks '"zero":'
inertia GET /serialization -H 'X-Inertia-Partial-Component: Serialization' -H 'X-Inertia-Partial-Data: rows.1.extra'
status_is 200
has '"rows":[{"name":"first","extra":10},{"name":"second","extra":20}]'

inertia GET /dashboard
status_is 200
has '"component":"Dashboard"'
has '"url":"/dashboard"'
has '"user":{"name":"Ada","roles":["admin"]}'
has '"feed":{"data":[{"name":"post-1","value":1}],"currentPage":1,"perPage":1,"total":3,"lastPage":3,"from":1,"to":1,"hasMore":true,"pageName":"page"}'
has '"appName":"AotSmoke"'
has '"auth":{"user":null}'
has '"requestShared":true'
has '"sharedProps":["errors","appName","auth","requestShared"]'
has '"deferredProps":{"default":["stats"],"charts":["chart"]}'
has '"mergeProps":["feed.data"]'
has '"scrollProps":{"feed":{"pageName":"page","previousPage":null,"nextPage":2,"currentPage":1,"reset":false}}'
has '"onceProps":{"countries":{"prop":"countries","expiresAt":1900000000000}'
has '"countries":["BE","FR"]'
has '"today":{"name":"today","value":7}'
lacks '"lazy":'
lacks '"flash":'

# Cursor request binding, generic cursor metadata and source-generated pages under Native AOT.
inertia GET /cursor
status_is 200
has '"feed":{"data":[{"name":"post-1","value":1}],"perPage":1,"nextCursor":"'
has '"scrollProps":{"feed":{"pageName":"cursor","previousPage":null,"nextPage":"'
has '"currentPage":1,"reset":false}}'
NEXT_CURSOR=$(sed -n 's/.*"nextCursor":"\([A-Za-z0-9_-]*\)".*/\1/p' "$T/b")
[ -n "$NEXT_CURSOR" ] || fail "cursor page has no next cursor"
inertia GET "/cursor?cursor=$NEXT_CURSOR"
status_is 200
has '"data":[{"name":"post-2","value":2}]'
has "\"currentPage\":\"$NEXT_CURSOR\""
PREVIOUS_CURSOR=$(sed -n 's/.*"previousCursor":"\([A-Za-z0-9_-]*\)".*/\1/p' "$T/b")
[ -n "$PREVIOUS_CURSOR" ] || fail "cursor page has no previous cursor"
inertia GET "/cursor?cursor=$PREVIOUS_CURSOR" -H 'X-Inertia-Infinite-Scroll-Merge-Intent: prepend'
status_is 200
has '"data":[{"name":"post-1","value":1}]'
has '"prependProps":["feed.data"]'
inertia GET '/cursor?cursor=%25%25%25'
status_is 200
has '"data":[{"name":"post-1","value":1}]'
cursor_logged() {
  grep -A1 -F 'dbug: Inertia.Net.Pagination[' "$T/app.log" | grep -qF -- 'Ignoring an invalid pagination cursor; loading the first page.'
}
for _ in $(seq 1 20); do
  cursor_logged && break
  sleep 0.1
done
cursor_logged || fail "Debug cursor diagnostic missing from the pagination logger"

# 4. Partial reload: only the requested props, plus always props.
inertia GET /dashboard -H 'X-Inertia-Partial-Component: Dashboard' -H 'X-Inertia-Partial-Data: stats,lazy'
status_is 200
has '"stats":{"name":"visits","value":1234}'
has '"lazy":"loaded"'
has '"filters":"all"'
has '"errors":{}'
lacks '"title":'
lacks '"count":'
lacks '"deferredProps"'

# 5. Deferred group load.
inertia GET /dashboard -H 'X-Inertia-Partial-Component: Dashboard' -H 'X-Inertia-Partial-Data: chart'
has '"chart":[1,2,3]'
lacks '"stats":'

# 6. Once prop the client already has: value skipped, metadata kept. Prepend scroll intent.
inertia GET '/dashboard?page=2' -H 'X-Inertia-Except-Once-Props: countries' -H 'X-Inertia-Infinite-Scroll-Merge-Intent: prepend'
lacks '"countries":['
has '"onceProps":{"countries":'
has '"prependProps":["feed.data"]'
has '"scrollProps":{"feed":{"pageName":"page","previousPage":1,"nextPage":3,"currentPage":2,"reset":false}}'
has '"url":"/dashboard?page=2"'

# 7. Stale asset version: 409 with X-Inertia-Location, before the handler.
req GET /dashboard -H 'X-Inertia: true' -H 'X-Inertia-Version: stale'
status_is 409
header_is X-Inertia-Location /dashboard # relative: the Host and scheme are not reflected

# 8. PUT redirect becomes 303.
inertia PUT /users/1
status_is 303
header_is Location /dashboard

# Typed dictionaries retain key formatting through generated metadata, including read-only date keys.
inertia GET /dictionary-keys
status_is 200
has '"00000000-0000-0000-0000-000000000000":{'
has '"2026-11-04T00:00:00Z":{'
has '"extra":2'

# 9. Validation failure (AddValidation + WithInertiaValidation): redirect back, errors on the next page, consumed once.
inertia POST /users -H 'Content-Type: application/json' -H "Referer: $BASE/users/create" --data '{"name":""}'
status_is 302
header_is Location "$BASE/users/create"
inertia GET /users/create
status_is 200
has '"errors":{"name":"'
has '"email":"'
inertia GET /users/create
has '"errors":{}'

# Generated CLR-to-JSON aliases and nested indices remain available under Native AOT.
inertia POST /validation-alias -H 'Precognition: true' -H 'Content-Type: application/json' --data '{"mail":"","items":[{"mail":""}]}'
status_is 422
has '"mail":['
has '"items.0.mail":['

# Non-Inertia clients still get the 400 problem details.
req POST /users -H 'Content-Type: application/json' --data '{"name":""}'
status_is 400

# 10. Valid form: flash survives the redirect.
inertia POST /users -H 'Content-Type: application/json' --data '{"name":"Ada","email":"ada@example.com"}'
status_is 302
header_is Location /dashboard
inertia GET /dashboard
has '"flash":{"toast":"Created Ada"}'

# 11. Back() with an error bag and flash.
inertia POST /back -H "Referer: $BASE/users/create"
status_is 302
header_is Location "$BASE/users/create"
inertia GET /users/create
has '"errors":{"createUser":{"email":"Taken"}}'
has '"flash":{"toast":"Rejected"}'

# 12. Flash round trip, consumed once.
inertia POST /flash
status_is 302
inertia GET /dashboard
has '"flash":{"toast":"Hello"}'
inertia GET /dashboard
lacks '"flash":'

# 13. Location(): 409 for Inertia requests, 302 otherwise.
inertia GET /external
status_is 409
header_is X-Inertia-Location https://example.com/landing
req GET /external
status_is 302
header_is Location https://example.com/landing

# 14. FastEndpoints (generator-discovered endpoints): page render, validation failure redirects back, flash after success.
inertia GET /fe/page
status_is 200
header_is X-Inertia true
has '"component":"Fe/Page"'
has '"framework":"FastEndpoints"'
has '"deferredProps":{"default":["lazy"]}'
inertia GET /fe/page -H 'X-Inertia-Partial-Component: Fe/Page' -H 'X-Inertia-Partial-Data: lazy'
has '"lazy":7'
inertia POST /fe/contacts -H 'Content-Type: application/json' -H "Referer: $BASE/fe/page" --data '{"name":""}'
status_is 302
header_is Location "$BASE/fe/page"
inertia GET /fe/page
has '"errors":{"name":"Name is required."}'
req POST /fe/contacts -H 'Content-Type: application/json' --data '{"name":""}'
status_is 400
inertia POST /fe/contacts -H 'Content-Type: application/json' --data '{"name":"Ada"}'
status_is 302
header_is Location /fe/page
inertia GET /fe/page
has '"flash":{"toast":"Contact Ada"}'

# 15. 1.4: MapInertia, cached props and their invalidation, CSP nonce, Vite prefetch, DevTools entries.
inertia GET /about
status_is 200
has '"component":"About"'
has '"since":2026'
inertia GET /dashboard
has '"cached":{"name":"cached","value":5}'
inertia GET /dashboard
has '"cached":{"name":"cached","value":5}'
has '"tagged":{"name":"tagged","value":1}'
inertia POST /cache/reset
status_is 302
inertia GET /dashboard
has '"cached":{"name":"set","value":6}'
has '"tagged":{"name":"tagged","value":2}'
req GET / -H 'X-Nonce: c21va2U='
has '<script data-page="app" nonce="c21va2U=" type="application/json">'
has '<script type="module" nonce="c21va2U=" src="/build/assets/app-4f2a91c3.js"></script>'
req GET /about -H 'X-Nonce: c21va2U='
has '<script nonce="c21va2U=">(()=>{const n=document.currentScript?.nonce,q=["/build/assets/Home-829a.js"]'
inertia GET /about -H 'X-Inertia-Devtools-Tab: smoke-tab'
ID=$(tr -d '\r' <"$T/h" | sed -n 's/^X-Inertia-Devtools-Id: //Ip')
[ -n "$ID" ] || fail "no X-Inertia-Devtools-Id header"
req GET "/_inertia/devtools/entries/$ID"
status_is 200
has '"requestType":"navigate"'
has '"tabUuid":"smoke-tab"'
has '"component":"About"'

req GET "/_inertia/devtools/entries?component=About&limit=1"
status_is 200
has '"requestType":"navigate"'
lacks '"__meta"'
lacks '"propValues"'
lacks '"http"'
req GET /healthz
ID=$(tr -d '\r' <"$T/h" | sed -n 's/^X-Inertia-Devtools-Id: //Ip')
req GET "/_inertia/devtools/entries/$ID"
status_is 200
has '"responseBody":{"status":"present","value":"ok"}'

# 16. Live props: page metadata, then the SignalR hub with a long-polling client made of curl calls (records end with 0x1E).
inertia GET /dashboard
has '"liveProps":{"live":{"listeners":[{"channel":{"name":"stats","type":"public"},"events":["StatsChanged"]}],"throttle":250}}'
has '"live":{"name":"live","value":1}'
req POST '/inertia-live/negotiate?negotiateVersion=1'
status_is 200
has '"transport":"LongPolling"'
CONNECTION_ID=$(sed -n 's/.*"connectionId":"\([^"]*\)".*/\1/p' "$T/b")
CONNECTION_TOKEN=$(sed -n 's/.*"connectionToken":"\([^"]*\)".*/\1/p' "$T/b")
hub_send() { req POST "/inertia-live?id=$CONNECTION_TOKEN" --data-binary "$1"$'\x1e'; status_is 200; }
hub_poll() { req GET "/inertia-live?id=$CONNECTION_TOKEN" --max-time 10; status_is 200; }
hub_poll # the first long poll returns at once
hub_send '{"protocol":"json","version":1}'
hub_poll
has '{}'
hub_send '{"type":1,"invocationId":"1","target":"Subscribe","arguments":["public","stats"]}'
hub_poll
has '{"type":3,"invocationId":"1","result":true}'
# X-Socket-Id (read with context.InertiaRequest()) leaves this connection out; the generic overload uses the page options (camelCase).
inertia POST /live/publish -H "X-Socket-Id: $CONNECTION_ID"
status_is 302
inertia POST /live/publish-page-options
status_is 302
hub_poll
has '{"type":1,"target":"inertia","arguments":["public:stats",{"__inertia":{"event":"StatsChanged","props":{"live":{"name":"live","value":3}}}}]}'
lacks '"Value":2'
# The JsonTypeInfo overload writes with that context's own options.
inertia POST /live/publish -H 'X-Socket-Id: someone-else'
status_is 302
hub_poll
has '"arguments":["public:stats",{"__inertia":{"event":"StatsChanged","props":{"live":{"Name":"live","Value":2}}}}]'

# The same publish reaches an SSE stream (the second local transport; with POSTGRES_URL or REDIS_URL set, the app also sends it
# through that backplane, and must not deliver its own message twice).
curl -sN --max-time 4 -H 'Accept: text/event-stream' "$BASE/inertia-live-sse?channel=public:stats" >"$T/sse" &
SSE_PID=$!
for _ in $(seq 1 40); do grep -q '^event: connected' "$T/sse" 2>/dev/null && break; sleep 0.1; done
inertia POST /live/publish-page-options
status_is 302
wait "$SSE_PID" || true
grep -q '^event: connected' "$T/sse" || fail "SSE stream did not connect: $(cat "$T/sse")"
[ "$(grep -c '^event: inertia' "$T/sse")" = 1 ] || fail "SSE stream did not get exactly one event: $(cat "$T/sse")"
grep -q '"channel":"public:stats"' "$T/sse" || fail "SSE event without its channel"

# 17. Named mount under /admin: its own version, shared props and error component.
req GET /admin/ -H 'X-Inertia: true' -H 'X-Inertia-Version: admin-1'
status_is 200
has '"component":"Admin/Index"'
has '"area":"admin"'
lacks '"appName"'
has '"version":"admin-1"'
inertia GET /admin/
status_is 409
header_is X-Inertia-Version admin-1
req GET /admin/missing -H 'X-Inertia: true' -H 'X-Inertia-Version: admin-1'
status_is 404
has '"component":"Admin/Error"'

# 18. A page record renders with the component it names.
inertia GET /typed/7
status_is 200
has '"component":"Typed/Show"'
has '"id":7'

# 19. Scoped loaders and server head tags.
inertia GET /scoped
status_is 200
has '"greeting":"hello from a scoped service"'
has '"head":["<title data-inertia=\"title\">Scoped &lt;AOT&gt;</title>","<meta name=\"description\" content=\"scoped &amp; head\" data-inertia=\"description\">"]'
req GET /scoped
has '<title data-inertia="title">Scoped &lt;AOT&gt;</title>'
has '<meta name="description" content="scoped &amp; head" data-inertia="description">'

# 20. Cookie authentication: Inertia visits are redirected to the login page like browser requests; fetches get 401.
inertia GET /secret
status_is 302
tr -d '\r' <"$T/h" | grep -qi '^Location: .*/login?ReturnUrl=%2Fsecret$' || fail "no redirect to the login page"
inertia PUT /secret
status_is 303
req GET /secret -H 'X-Requested-With: XMLHttpRequest'
status_is 401

# 21. QuickJS renders the page in the app's process (the Svelte fixture bundle on the /quickjs mount).
req GET /quickjs/
status_is 200
has 'data-server-rendered="true"'
has '<a href="/" class="brand">Probe</a>'

if [ "$FAILURES" -gt 0 ]; then
  echo "$FAILURES smoke check(s) failed. App log:"
  cat "$T/app.log"
  exit 1
fi
echo "AOT smoke: all checks passed."
