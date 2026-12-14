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
  repeat_p50_ms: ['Repeat visit', 'ms'],
  rps: ['Throughput', 'req/s'],
  ready_ms: ['Startup to ready', 'ms'],
  peak_mib: ['Peak memory', 'MiB'],
  first_kib: ['First response size', 'KiB'],
}

function Choice<T extends string>({ label, options, value, onChange }: {
  label: string
  options: Record<T, string | string[]>
  value: T
  onChange: (value: T) => void
}) {
  return (
    <label className="grid min-w-0 gap-1.5 text-xs font-medium text-muted-foreground">
      {label}
      <select
        className="h-10 w-full rounded-md border border-input bg-card px-2 text-sm text-foreground"
        value={value}
        onChange={(event) => onChange(event.target.value as T)}
      >
        {(Object.keys(options) as T[]).map((key) => (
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
  const [route, setRoute] = useState<keyof typeof results.routes>('/todos')
  const [workers, setWorkers] = useState('1')
  const [build, setBuild] = useState<keyof typeof results.builds>('jit')
  const [cache, setCache] = useState(true)
  const [prewarm, setPrewarm] = useState(false)
  const [behind, setBehind] = useState(false)
  const [baseline, setBaseline] = useState<keyof typeof modes>('off')
  const [metric, setMetric] = useState<keyof typeof metrics>('first_ms')

  const mode = cacheMode(cache, prewarm, behind)
  // The generator checks every route/build/worker combination has all five runs per renderer.
  const rows = results.samples.filter((row) => row.path === route && row.workers === Number(workers) && row.build === build)
  const comparison: (keyof typeof modes)[] = mode === baseline ? [mode] : [mode, baseline]
  const series = comparison.map((key, i) => ({
    label: key === 'behind' && (metric === 'first_ms' || metric === 'first_kib') ? 'Render-behind (browser draws page)' : modes[key],
    color: i === 0 ? 'var(--primary)' : 'var(--muted-foreground)',
  }))
  const data = Object.entries(results.renderers).map(([renderer, label]) => {
    const samples = rows.filter((row) => row.renderer === renderer)
    const values = comparison.map((key) => samples.find((row) => row.cache === key)![metric])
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
      <div className="grid grid-cols-2 gap-3 sm:grid-cols-[1.3fr_1fr_1fr]">
        <div className="col-span-2 sm:col-span-1">
          <Choice label="Page" options={results.routes} value={route} onChange={setRoute} />
        </div>
        <Choice label="Workers" options={{ 1: '1 worker', 4: '4 workers', 10: '10 workers' }} value={workers} onChange={setWorkers} />
        <Choice label=".NET build" options={results.builds} value={build} onChange={setBuild} />
      </div>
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
        <Choice label="Measure" options={metrics} value={metric} onChange={setMetric} />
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
