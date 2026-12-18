import { RotateCcw } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import timings from '../lib/preload-timings.json'
import './PreloadTiming.css'

const clients = [...new Set(timings.map(row => row.client))]
const scale = 550

function usePlayback() {
  const [play, setPlay] = useState(0)
  const figure = useRef<HTMLElement>(null)

  useEffect(() => {
    if (!figure.current || !('IntersectionObserver' in window)) return
    const observer = new IntersectionObserver(([entry]) => {
      if (entry.isIntersecting) {
        setPlay(n => n || 1)
        observer.disconnect()
      }
    }, { threshold: 0.25 })
    observer.observe(figure.current)
    return () => observer.disconnect()
  }, [])

  const replay = (
    <button type="button" onClick={() => setPlay(n => n + 1)}
      className="flex cursor-pointer items-center gap-1 text-xs text-muted-foreground hover:text-foreground motion-reduce:hidden">
      <RotateCcw size={14} aria-hidden /> Replay
    </button>
  )
  return { figure, play, replay }
}

export function PreloadWaterfall() {
  const { figure, play, replay } = usePlayback()
  return (
    <figure ref={figure} className="not-prose my-6 rounded-xl border p-4 text-sm">
      <figcaption className="mb-4 flex flex-wrap items-center justify-between gap-2">
        <strong>How the browser discovers modules</strong>
        {replay}
      </figcaption>
      <div key={play} className={play ? 'preload-playing' : ''}>
        {['Entry only', 'Page + imports'].map((label, parallel) => (
          <div className="mb-4" key={label}>
            <div className="mb-2 text-xs font-medium">{label} · {parallel ? 'Requests can overlap' : 'Each request waits for discovery'}</div>
            {['App', 'Home', 'Layout'].map((name, index) => (
              <div key={name} className="mt-1 grid grid-cols-[4rem_1fr] items-center text-xs">
                <span>{name}</span>
                <div className="rounded bg-muted">
                  <div className={`preload-bar h-3 w-1/3 rounded ${parallel ? 'bg-teal-600 dark:bg-teal-400' : 'bg-blue-600 dark:bg-blue-400'}`}
                    style={{ marginLeft: `${parallel ? 0 : index * 100 / 3}%`, animationDuration: '800ms',
                      animationDelay: `${parallel ? 0 : index * 800}ms` }} />
                </div>
              </div>
            ))}
          </div>
        ))}
      </div>
      <p className="text-xs text-muted-foreground">Illustrative request order after HTML arrives. Actual download times vary.</p>
    </figure>
  )
}

function change(before: number, after: number) {
  if (before === after) return 'unchanged'
  return `${(Math.abs(before - after) / before * 100).toFixed(1)}% ${after < before ? 'earlier' : 'later'}`
}

export function PreloadTiming() {
  const [client, setClient] = useState(clients[0])
  const { figure, play, replay } = usePlayback()
  return (
    <figure ref={figure} aria-label="Cold page load timings" className="not-prose my-6 rounded-xl border p-4 text-sm">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex rounded-lg bg-muted p-1" role="group" aria-label="Framework">
          {clients.map(name => (
            <button type="button" key={name} aria-pressed={name === client} onClick={() => setClient(name)}
              className="cursor-pointer rounded-md px-2 py-1 text-xs font-medium aria-pressed:bg-background aria-pressed:shadow-sm">
              {name}
            </button>
          ))}
        </div>
        {replay}
      </div>
      <div aria-live="polite" key={`${client}-${play}`} className={play ? 'preload-playing' : ''}>
        {timings.filter(row => row.client === client).map(row => (
          <div className="mt-5" key={row.mode}>
            <div className="mb-2 flex flex-wrap items-baseline gap-x-2">
              <strong>{row.mode}</strong>
              <span className="text-xs text-muted-foreground">
                {row.mode === 'SPA' ? 'JavaScript builds the page' : 'HTML can paint before hydration'}
              </span>
            </div>
            {(['entry', 'imports'] as const).map(hint => (
              <div key={hint} className="mt-3">
                <div className="flex flex-wrap justify-between gap-x-2 text-xs tabular-nums">
                  <span>{hint === 'entry' ? 'Entry only' : 'Page + imports'}</span>
                  <span>Paint {row[hint].paint} ms · Mount {row[hint].mount} ms</span>
                </div>
                <div className="mt-1.5 space-y-1" aria-hidden>
                  {(['paint', 'mount'] as const).map(metric => (
                    <div className="h-1.5 rounded-full bg-muted" key={metric}>
                      <div className={`preload-bar h-full rounded-full ${metric === 'paint' ? 'bg-teal-600 dark:bg-teal-400' : 'bg-blue-600 dark:bg-blue-400'}`}
                        style={{ width: `${100 * row[hint][metric] / scale}%`, animationDuration: `${row[hint][metric] * 6}ms` }} />
                    </div>
                  ))}
                </div>
              </div>
            ))}
            <p className="mt-2 text-xs leading-5 text-muted-foreground">
              Paint {change(row.entry.paint, row.imports.paint)} · Mount {change(row.entry.mount, row.imports.mount)}
            </p>
          </div>
        ))}
      </div>
      <figcaption className="mt-4 flex flex-wrap items-center gap-3 text-xs text-muted-foreground">
        <span className="flex items-center gap-1"><span className="size-2 rounded-full bg-teal-600 dark:bg-teal-400" /> First contentful paint</span>
        <span className="flex items-center gap-1"><span className="size-2 rounded-full bg-blue-600 dark:bg-blue-400" /> Mount</span>
        <span className="ml-auto">0–{scale} ms</span>
        <span>Changes use the displayed whole milliseconds.</span>
      </figcaption>
    </figure>
  )
}
