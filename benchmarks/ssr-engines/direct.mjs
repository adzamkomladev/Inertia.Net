// The embedded IIFE bundle rendered in-process under Node (V8) or Bun (JSC): no HTTP, so it separates the engine's render cost from
// the sidecar's transport cost. Same phases and JSON-line fields as the .NET harness (`engine: "direct"`, `variant: node|bun`).
// Each of T worker_threads loads its own copy of the bundle (one isolate/context per thread, like the embedded engines' reuse mode).
//   node direct.mjs --page todos-25 [--framework react] [--threads 1] [--warmup 2] [--measure 5] [--max-samples 400000] [--tag X]
//   bun direct.mjs ...
import { createHash } from 'node:crypto'
import { readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { Worker, isMainThread, parentPort, workerData } from 'node:worker_threads'

const root = dirname(fileURLToPath(import.meta.url))
const runtime = process.versions.bun ? 'bun' : 'node'

if (isMainThread) await main()
else await worker()

async function main() {
  const opt = { framework: 'react', threads: '1', warmup: '2', measure: '5', 'max-samples': '400000', tag: '' }
  const argv = process.argv.slice(2)
  for (let i = 0; i < argv.length; i += 2) {
    if (!argv[i].startsWith('--') || argv[i + 1] === undefined) fail(`bad argument ${argv[i]}`, 64)
    opt[argv[i].slice(2)] = argv[i + 1]
  }
  if (!opt.page) fail('--page is required', 64)
  const loadavg = Number(readFileSync('/proc/loadavg', 'utf8').split(' ')[0])
  const threads = Number(opt.threads), cap = Number(opt['max-samples'])
  const json = readFileSync(join(root, 'pages', `${opt.page}.json`), 'utf8').trim()
  const golden = readFileSync(join(root, 'pages', 'golden', opt.framework, `${opt.page}.html`), 'utf8')
  const bundle = join(root, 'dist', opt.framework, 'embedded.js')
  const phase = new Int32Array(new SharedArrayBuffer(4))
  const rssBeforeInit = process.memoryUsage.rss()

  const t0 = performance.now()
  const workers = Array.from({ length: threads }, () => new Worker(fileURLToPath(import.meta.url), { workerData: { bundle, json, cap, phase } }))
  const next = (w) => new Promise((resolve, reject) => { w.once('message', resolve); w.once('error', reject) })
  const ready = await Promise.all(workers.map(next))
  const initMs = performance.now() - t0
  const rssAfterInit = process.memoryUsage.rss()
  const firsts = await Promise.all(workers.map((w) => { const p = next(w); w.postMessage('start'); return p }))
  for (const f of firsts) check(f.output, golden, opt.page)

  await sleep(Number(opt.warmup) * 1000)
  const rssAfterWarmup = process.memoryUsage.rss()
  const cpu0 = process.cpuUsage()
  const m0 = performance.now()
  Atomics.store(phase, 0, 1)
  await sleep(Number(opt.measure) * 1000)
  const dones = workers.map(next)
  Atomics.store(phase, 0, 2)
  const results = await Promise.all(dones)
  const seconds = (performance.now() - m0) / 1000
  const cpu = process.cpuUsage(cpu0)
  const rssAfter = process.memoryUsage.rss()
  const peak = Number(/VmHWM:\s+(\d+)/.exec(readFileSync('/proc/self/status', 'utf8'))[1]) * 1024
  for (const r of results) check(r.output, golden, `${opt.page} (last render)`)
  await Promise.all(workers.map((w) => w.terminate()))

  const renders = results.reduce((s, r) => s + r.count, 0)
  const all = new Float64Array(results.reduce((s, r) => s + r.samples.length, 0))
  let k = 0
  for (const r of results) for (const v of r.samples) all[k++] = v
  all.sort()
  const pct = (p) => (all.length ? all[Math.min(all.length - 1, Math.ceil(p * all.length) - 1)] / 1000 : 0)
  const mib = (b) => r1(b / 1048576)
  const cpuMicros = cpu.user + cpu.system
  console.log(JSON.stringify({
    kind: 'run', engine: 'direct', variant: runtime, framework: opt.framework, page: opt.page, threads, instances: null, server_gc: null,
    warmup_s: Number(opt.warmup), measure_s: Math.round(seconds * 1000) / 1000, renders, samples: all.length,
    p50_us: r1(pct(0.5)), p95_us: r1(pct(0.95)), p99_us: r1(pct(0.99)), mean_us: r1(all.reduce((s, v) => s + v, 0) / (all.length || 1) / 1000),
    renders_per_s: r1(renders / seconds), cpu_us_per_render: r1(cpuMicros / renders), cpu_self_us_per_render: r1(cpuMicros / renders),
    cpu_child_us_per_render: null, alloc_bytes_per_render: null,
    rss_before_init_mib: mib(rssBeforeInit), rss_after_init_mib: mib(rssAfterInit), rss_after_warmup_mib: mib(rssAfterWarmup),
    rss_peak_mib: mib(peak), rss_after_mib: mib(rssAfter), child_rss_after_mib: null,
    engine_heap_after_init_mib: mib(ready.reduce((s, r) => s + r.heap, 0)), engine_heap_after_mib: mib(results.reduce((s, r) => s + r.heap, 0)),
    compile_ms: null, init_ms: r1(initMs), first_render_ms: r1(Math.max(...firsts.map((f) => f.ms))),
    process_uptime_ms: r1(process.uptime() * 1000), out_bytes: Buffer.byteLength(golden), sha256: sha(golden), parity: 'ok',
    loadavg_before: loadavg, tag: opt.tag, extra: { runtime_version: process.versions.bun ?? process.versions.node }, at: new Date().toISOString(),
  }))
}

async function worker() {
  const { bundle, json, cap, phase } = workerData
  ;(0, eval)(readFileSync(bundle, 'utf8')) // global script: defines globalThis.renderInertiaPage
  const render = globalThis.renderInertiaPage
  parentPort.postMessage({ heap: process.memoryUsage().heapUsed })
  await new Promise((resolve) => parentPort.once('message', resolve))
  let t = process.hrtime.bigint()
  let output = await render(json)
  parentPort.postMessage({ ms: Number(process.hrtime.bigint() - t) / 1e6, output })
  const samples = new Float64Array(cap)
  let n = 0
  while (Atomics.load(phase, 0) < 2) {
    const measuring = Atomics.load(phase, 0) === 1
    t = process.hrtime.bigint()
    output = await render(json)
    if (measuring) samples[n++ % cap] = Number(process.hrtime.bigint() - t)
  }
  parentPort.postMessage({ count: n, samples: samples.subarray(0, Math.min(n, cap)), output, heap: process.memoryUsage().heapUsed })
}

function normalize(output) {
  const { head, body } = JSON.parse(output)
  return head.join('\n') + '\n<!--inertia-body-->\n' + body
}

function check(output, golden, what) {
  const got = normalize(output)
  if (got === golden) return
  let i = 0
  while (i < got.length && i < golden.length && got[i] === golden[i]) i++
  fail(`parity: ${what}: sha256 ${sha(got)} != golden ${sha(golden)}; first difference at char ${i}\n  got:    ...${got.slice(Math.max(0, i - 80), i + 80)}...\n  golden: ...${golden.slice(Math.max(0, i - 80), i + 80)}...`, 2)
}

function sha(s) { return createHash('sha256').update(s).digest('hex') }
function r1(v) { return Math.round(v * 10) / 10 }
function sleep(ms) { return new Promise((resolve) => setTimeout(resolve, ms)) }
function fail(message, code) { console.error(`error: ${message}`); process.exit(code) }
