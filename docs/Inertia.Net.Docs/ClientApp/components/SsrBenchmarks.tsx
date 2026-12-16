import { useState } from 'react'
import results from '../lib/generated-ssr-benchmarks.json'
import { CodeBlock } from './CodeBlock'
import { Bars } from './Visuals'

const modes = {
  off: 'No cache',
  cached: 'Cache only',
  prewarmed: 'Cache + prewarm',
  behind: 'Cache + render-behind',
  'prewarmed-behind': 'Cache + both',
}

const metrics = {
  first_ms: ['First visit', 'ms'],
  repeat_p50_ms: ['Early repeat visit', 'ms'],
  rps: ['Throughput', 'req/s'],
  load_p50_ms: ['Latency under load · p50', 'ms'],
  load_p95_ms: ['Latency under load · p95', 'ms'],
  load_p99_ms: ['Latency under load · p99', 'ms'],
  ready_ms: ['Startup to ready', 'ms'],
  peak_mib: ['Peak memory before load', 'MiB'],
  first_kib: ['First response size', 'KiB'],
}

type Sample = (typeof results.samples)[number]
const split = (row: Sample) => `${row.app_vcpus}+${row.driver_vcpus}`
const profiles: Record<string, string> = {}
for (const row of results.samples) {
  profiles[split(row)] ??= `${row.app_vcpus} app + ${row.driver_vcpus} driver`
}

function Choice<T extends string>({ label, options, value, onChange, available }: {
  label: string
  options: Record<T, string | string[]>
  value: T
  onChange: (value: T) => void
  available?: (key: T) => boolean
}) {
  const keys = (Object.keys(options) as T[]).filter((key) => !available || available(key))
  return (
    <label className="grid min-w-0 gap-1.5 text-xs font-medium text-muted-foreground">
      {label}
      <select
        className="h-10 w-full rounded-md border border-input bg-card px-2 text-sm text-foreground disabled:cursor-default disabled:bg-muted"
        disabled={keys.length === 1}
        value={value}
        onChange={(event) => onChange(event.target.value as T)}
      >
        {keys.map((key) => (
          <option key={key} value={key}>{typeof options[key] === 'string' ? options[key] : options[key][0]}</option>
        ))}
      </select>
    </label>
  )
}

function cacheMode(cache: boolean, prewarm: boolean, behind: boolean): keyof typeof modes {
  if (!cache) return 'off'
  if (prewarm) return behind ? 'prewarmed-behind' : 'prewarmed'
  return behind ? 'behind' : 'cached'
}

export function SsrBenchmarks() {
  const [profile, setProfile] = useState(split(results.samples[0]))
  const [preferredRoute, setRoute] = useState('/todos')
  const [preferredWorkers, setWorkers] = useState('1')
  const [preferredBuild, setBuild] = useState('jit')
  const [cache, setCache] = useState(true)
  const [prewarm, setPrewarm] = useState(false)
  const [behind, setBehind] = useState(false)
  const [baseline, setBaseline] = useState<keyof typeof modes>('off')
  const [preferredMetric, setMetric] = useState<keyof typeof metrics>('first_ms')

  const mode = cacheMode(cache, prewarm, behind)
  // Keep the user's choices when switching back from a more limited benchmark run.
  const measured = results.samples.filter((row) => split(row) === profile)
  const routes = Object.fromEntries(Object.entries(results.routes).filter(([path]) => measured.some((row) => row.path === path)))
  const route = preferredRoute in routes ? preferredRoute : Object.keys(routes)[0]
  const page = measured.filter((row) => row.path === route)
  const counts = Object.fromEntries(page.map(({ workers }) => [workers, workers === 1 ? '1 worker' : `${workers} workers`]))
  const workers = preferredWorkers in counts ? preferredWorkers : Object.keys(counts)[0]
  const pool = page.filter((row) => row.workers === Number(workers))
  const builds = Object.fromEntries(Object.entries(results.builds).filter(([key]) => pool.some((row) => row.build === key)))
  const build = preferredBuild in builds ? preferredBuild : Object.keys(builds)[0]
  // Each published combination has all six renderers and all five cache modes.
  const rows = pool.filter((row) => row.build === build)
  const hasMetric = (key: keyof typeof metrics) => rows[0][key] != null
  const metric = hasMetric(preferredMetric) ? preferredMetric : 'first_ms'
  const comparison: (keyof typeof modes)[] = mode === baseline ? [mode] : [mode, baseline]
  const series = comparison.map((key, i) => ({
    label: key === 'behind' && (metric === 'first_ms' || metric === 'first_kib') ? 'Render-behind (browser draws page)' : modes[key],
    color: i === 0 ? 'var(--primary)' : 'var(--muted-foreground)',
  }))
  const data = Object.entries(results.renderers).map(([renderer, label]) => {
    const samples = rows.filter((row) => row.renderer === renderer)
    const values = comparison.map((key) => samples.find((row) => row.cache === key)![metric]!)
    const change = values[1] ? Math.round((values[0] / values[1] - 1) * 1000) / 10 : null
    const note = change === null ? undefined : `${change > 0 ? '+' : ''}${change}%`
    return { label, values, note }
  })
  const [title, unit] = metrics[metric]
  const code = [
    '// Inside AddInertia, after choosing your renderer',
    'o.Ssr.Mode = SsrMode.Preferred;',
    `o.Ssr.Cache.Duration = ${cache ? 'TimeSpan.FromHours(1)' : 'TimeSpan.Zero'};`,
    `o.Ssr.Cache.RenderBehind = ${cache && behind};`,
    ...(cache && prewarm ? [`o.Ssr.Cache.PrewarmPaths.Add("${route}");`] : []),
  ].join('\n')

  return (
    <section className="not-prose my-6 text-sm" aria-label="SSR comparison">
      <div className="grid gap-3 sm:grid-cols-2">
        <Choice label="vCPUs" options={profiles} value={profile} onChange={setProfile} />
        <Choice label="Page" options={routes} value={route} onChange={setRoute} />
        <Choice label="Workers" options={counts} value={workers} onChange={setWorkers} />
        <Choice label=".NET build" options={builds} value={build} onChange={setBuild} />
      </div>
      <p className="mt-2 text-xs leading-5 text-muted-foreground" role="status">
        The app and all renderers share {rows[0].app_vcpus} vCPUs. The load driver uses {rows[0].driver_vcpus} separate vCPUs.
        {measured.length === rows.length && ` This run covers ${routes[route]}, ${counts[workers]} and ${builds[build]} only.`}
      </p>
      <fieldset className="mt-4 border-y border-border py-3">
        <legend className="sr-only">SSR features</legend>
        <div className="flex flex-wrap gap-x-3 gap-y-1 sm:gap-x-6">
          {[
            { label: 'Cache HTML', checked: cache, change: setCache, disabled: false },
            { label: 'Prewarm', checked: cache && prewarm, change: setPrewarm, disabled: !cache },
            { label: 'Render-behind', checked: cache && behind, change: setBehind, disabled: !cache },
          ].map(({ label, checked, change, disabled }) => (
            <label key={label} className="flex min-h-9 cursor-pointer items-center gap-2 font-medium has-disabled:cursor-default has-disabled:text-muted-foreground">
              <input type="checkbox" className="size-4 accent-primary" disabled={disabled} checked={checked} onChange={(e) => change(e.target.checked)} />
              {label}
            </label>
          ))}
        </div>
        <p role="status" className="mt-1 min-h-12 leading-6 text-muted-foreground">
          <strong className="font-semibold text-foreground">First visit: </strong>
          {mode === 'off' && 'the server builds HTML on every visit. Enable caching to try prewarming and render-behind.'}
          {mode === 'cached' && 'the visitor waits for HTML. Later visitors get the saved copy.'}
          {mode === 'prewarmed' && 'the app already saved the HTML at startup. Check “Startup to ready” to see that cost.'}
          {mode === 'behind' && 'the browser draws the page. The server saves HTML after responding. Repeat visits here start once it’s ready.'}
          {mode === 'prewarmed-behind' && 'the visitor gets HTML because prewarming finished. Render-behind only changes what happens on a miss.'}
        </p>
      </fieldset>
      <div className="mt-4 grid gap-3 sm:grid-cols-2">
        <Choice label="Measure" options={metrics} value={metric} onChange={setMetric} available={hasMetric} />
        <Choice label="Compare with" options={modes} value={baseline} onChange={setBaseline} />
      </div>
      <div aria-live="polite" aria-atomic="true">
        <Bars title={title} unit={unit} lowerIsBetter={metric !== 'rps'} data={data} series={series} />
        <p className="-mt-4 mb-5 text-xs leading-5 text-muted-foreground">
          {mode === baseline ? 'Both settings match, so only one bar is shown.' : `Percentages show the change from “${modes[baseline]}” to your selection.`}
        </p>
      </div>
      <details>
        <summary className="cursor-pointer font-medium text-primary">Show C# cache settings for {modes[mode]}</summary>
        <CodeBlock className="language-csharp px-4 text-xs"><code>{code}</code></CodeBlock>
      </details>
    </section>
  )
}
