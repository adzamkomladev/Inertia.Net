import { Pause, Play, RotateCcw } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import steps from '../lib/adaptive-pool.json'

const engines = ['V8', 'QuickJS'] as const
const metrics = [
  { key: 'rps', label: 'Throughput', unit: 'responses/s', max: 6000 },
  { key: 'cores', label: 'App CPU', unit: 'cores', max: 6 },
  { key: 'rss', label: 'Peak RSS', unit: 'MiB', max: 320 },
] as const

export function AdaptivePool() {
  const [index, setIndex] = useState(0)
  const [playing, setPlaying] = useState(false)
  const figure = useRef<HTMLElement>(null)
  const interacted = useRef(false)
  const step = steps[index]
  const last = index === steps.length - 1
  const Icon = playing ? Pause : last ? RotateCcw : Play

  useEffect(() => {
    if (!figure.current || !('IntersectionObserver' in window)) return
    const motion = window.matchMedia('(prefers-reduced-motion: reduce)')
    const stop = () => setPlaying(false)
    const observer = new IntersectionObserver(([entry]) => {
      if (!entry.isIntersecting) return
      if (!motion.matches && !interacted.current) setPlaying(true)
      observer.disconnect()
    }, { threshold: 0.35 })
    observer.observe(figure.current)
    motion.addEventListener('change', stop)
    return () => {
      observer.disconnect()
      motion.removeEventListener('change', stop)
    }
  }, [])

  useEffect(() => {
    if (!playing) return
    if (last) {
      setPlaying(false)
      return
    }
    const timer = window.setTimeout(() => setIndex(index + 1), 1600)
    return () => window.clearTimeout(timer)
  }, [playing, index, last])

  return (
    <figure ref={figure} aria-label="Adaptive pool performance" className="not-prose my-6 rounded-xl border p-4 text-sm">
      <div className="flex items-center justify-between gap-2">
        <strong className="tabular-nums">{step.workers} of 10 workers</strong>
        <button type="button" className="flex cursor-pointer items-center gap-1 rounded-md border px-3 py-1.5 text-xs hover:bg-muted"
          onClick={() => {
            interacted.current = true
            if (last) setIndex(0)
            setPlaying(!playing)
          }}>
          <Icon size={14} aria-hidden /> {playing ? 'Pause' : last ? 'Replay' : 'Play'}
        </button>
      </div>
      <div aria-hidden className="my-3 grid grid-cols-10 gap-1.5">
        {Array.from({ length: 10 }, (_, i) => (
          <div key={i} className={`h-5 rounded-sm motion-safe:transition-colors motion-safe:duration-500 ${i < step.workers ? 'bg-foreground' : 'bg-muted'}`} />
        ))}
      </div>
      <div role="group" aria-label="Observed workers" className="grid grid-cols-6 gap-1 rounded-lg bg-muted p-1">
        {steps.map(({ workers }, i) => (
          <button key={workers} type="button" aria-pressed={i === index}
            className="cursor-pointer rounded-md py-1.5 font-medium tabular-nums hover:bg-background/50 aria-pressed:bg-background aria-pressed:shadow-sm"
            onClick={() => {
              interacted.current = true
              setPlaying(false)
              setIndex(i)
            }}>{workers}</button>
        ))}
      </div>
      <div aria-live={playing ? 'off' : 'polite'} aria-atomic="true">
        {metrics.map(({ key, label, unit, max }) => (
          <div key={key} className="mt-5">
            <div className="mb-2 flex items-baseline justify-between">
              <strong>{label}</strong>
              <span className="text-xs text-muted-foreground">{unit}</span>
            </div>
            {engines.map(engine => (
              <div key={engine} className="mt-1 grid grid-cols-[3.5rem_1fr_4.5rem] items-center gap-2 text-xs">
                <span>{engine}</span>
                <div aria-hidden className="h-2.5 rounded-full bg-muted">
                  <div className={`h-full rounded-full motion-safe:transition-[width] motion-safe:duration-700 ${engine === 'V8' ? 'bg-blue-600 dark:bg-blue-400' : 'bg-teal-600 dark:bg-teal-400'}`}
                    style={{ width: `${100 * step[engine][key] / max}%` }} />
                </div>
                <span className="text-right font-medium tabular-nums">{step[engine][key].toFixed(2)}</span>
              </div>
            ))}
          </div>
        ))}
      </div>
      <figcaption className="mt-4 border-t pt-3 text-xs leading-5 text-muted-foreground">
        Select a worker count to pause. Each step shows three-run medians for uncached React SSR.
        Playback shows the measured steps, not elapsed time.
      </figcaption>
      <details className="mt-3">
        <summary className="cursor-pointer text-xs font-medium">All worker counts</summary>
        {engines.map(engine => (
          <table key={engine} className="mt-3 w-full text-right text-xs tabular-nums">
            <caption className="mb-1 text-left font-semibold">{engine}</caption>
            <thead><tr><th className="text-left">Workers</th><th>Resp/s</th><th>Cores</th><th>RSS (MiB)</th></tr></thead>
            <tbody>{steps.map(row => (
              <tr key={row.workers} className="border-t">
                <th scope="row" className="py-1 text-left">{row.workers}</th>
                {metrics.map(({ key }) => <td key={key}>{row[engine][key].toFixed(2)}</td>)}
              </tr>
            ))}</tbody>
          </table>
        ))}
      </details>
    </figure>
  )
}
