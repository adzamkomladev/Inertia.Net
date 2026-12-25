import React, { memo, useEffect } from 'react'
import { createInertiaApp, Deferred, router, http } from '@inertiajs/react'
// --- row/prop delta helper: tag header out, tag header in, tags only sent while the client still holds that exact object
const held = new Map()
if (window.__delta) {
  http.onRequest((c) => {
    const p = window.__page?.(); const only = c.headers?.['X-Inertia-Partial-Data']
    if (p && only) { const t = only.split(',').filter(k => held.get(k)?.value === p.props[k] && held.get(k)).map(k => k + '=' + held.get(k).tag); if (t.length) c.headers['X-Props-Held'] = t.join(',') }
    return c })
  let pending = null
  http.onResponse((r) => { pending = r.headers['x-props-tags'] ?? null; return r })
  router.on('success', (e) => { window.__cur = e.detail.page; if (pending) for (const kv of pending.split(',')) { const i = kv.indexOf('='); const k = kv.slice(0, i); held.set(k, { tag: kv.slice(i + 1), value: e.detail.page.props[k] }) } })
  window.__page = () => window.__cur
}
// --- early deferred fetch: hand the response the inline script already asked for to the client
if (window.__early) {
  const base = http.getClient()
  http.setClient({ async request(c) {
    const e = window.__early; const only = c.headers?.['X-Inertia-Partial-Data']
    if (e && only === e.only) { window.__early = null; const r = await e.promise; if (r.ok) return { status: r.status, data: await r.text(), headers: Object.fromEntries(r.headers) } }
    return base.request(c) } })
}
const mark = (n) => { window.__marks ??= {}; window.__marks[n] ??= performance.now() }
function Stats({ stats }) { useEffect(() => mark('stats'), []); return <b id="stats">{stats.total}</b> }
function Dash({ stats, user }) { useEffect(() => mark('page'), []); return <main><h1>Hi {user}</h1>{stats === undefined ? <Deferred data="stats" fallback={<i>loading</i>}><Stats stats={stats ?? {}} /></Deferred> : <Stats stats={stats} />}</main> }
window.__renders = 0
const Row = memo(function Row({ row }) { window.__renders++; return <tr><td>{row.id}</td><td>{row.title}</td><td>{row.assignee}</td><td>{row.status}</td><td>{row.due}</td><td>{row.notes}</td></tr> })
function List({ todos, tick }) { return <div><p id="tick">{tick}</p><table><tbody>{todos.map(r => <Row key={r.id} row={r} />)}</tbody></table></div> }
const pages = { Dash, List }
window.__router = router
createInertiaApp({ resolve: (n) => pages[n] })
