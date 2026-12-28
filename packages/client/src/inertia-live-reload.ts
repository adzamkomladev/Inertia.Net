// Reloads props when a live event arrives, for props that cannot be Live() on the server: Scroll(...) and Merge(...) feeds.
// const stop = liveReload(live, liveEvents.PostCreated, { only: ['posts'], reset: ['posts'] }), with `live` the value given to
// createInertiaApp({ live }) and liveEvents from the generated routes.ts (o.TypeScript.LiveEvents(...) on the server).
import { router } from '@inertiajs/core'
import type { LiveChannel, LiveEnvelope, LiveOptions } from '@inertiajs/core'

export type LiveReloadOptions = {
  /** The props to reload. */
  only: string[]
  /** Props to replace instead of merge, e.g. a scroll prop, so the reload brings no duplicates. */
  reset?: string[]
  /** Events within this many milliseconds become one reload. Default 250. */
  debounce?: number
  /** Random extra debounce per subscription in ms, below this bound. Does not extend maxWait. Default 0. */
  jitter?: number
  /** Bound a continuous burst, in ms from the first event. A hidden tab or active visit delays dispatch. */
  maxWait?: number
  /** Reset once after rejoining a channel with a gap. Requires a transport that reports rejoined channels. */
  reloadOnReconnect?: boolean
}

export function liveReload(
  live: LiveOptions,
  event: { name: string; channel: LiveChannel },
  { only, reset, debounce = 250, jitter = 0, maxWait, reloadOnReconnect }: LiveReloadOptions,
): () => void {
  const { transport } = live
  // Pick once so later events in a burst can only push the timer back.
  const delay = jitter > 0 && Number.isFinite(jitter) ? debounce + Math.floor(Math.random() * jitter) : debounce
  let timer: ReturnType<typeof setTimeout> | undefined
  let deadline: ReturnType<typeof setTimeout> | undefined
  const visibility = (reloadOnReconnect || maxWait !== undefined) && typeof document !== 'undefined' ? document : undefined
  let visiting = 0
  let waiting = false

  const reload = () => {
    clearTimeout(timer)
    clearTimeout(deadline)
    deadline = undefined
    // A reload during another visit could be overwritten by it, or cancel it: wait for it to finish.
    if (visiting > 0 || visibility?.hidden) {
      waiting = true
      return
    }
    waiting = false
    router.reload({ only, reset, preserveErrors: true })
  }

  const schedule = () => {
    if (waiting) return
    clearTimeout(timer)
    timer = setTimeout(reload, delay)
    if (maxWait !== undefined) deadline ??= setTimeout(reload, maxWait)
  }

  const handler = (payload: unknown) => {
    const envelope = (payload as LiveEnvelope | null)?.__inertia
    if (envelope?.event !== undefined && envelope.event !== event.name) return
    // This client caused the broadcast: it already has the change.
    if (envelope?.socketId && envelope.socketId === transport.socketId?.()) return
    schedule()
  }

  const stopStart = router.on('start', () => void visiting++)
  const stopFinish = router.on('finish', () => {
    visiting = Math.max(0, visiting - 1)
    if (visiting === 0 && waiting) reload()
  })
  const unsubscribe =
    'subscribeToChannel' in transport
      ? transport.subscribeToChannel(event.channel, handler)
      : transport.subscribe(event.channel, event.name, handler)
  const resume = () => {
    if (waiting) reload()
  }
  visibility?.addEventListener('visibilitychange', resume)
  const capable = transport as { onRejoin?: (channel: LiveChannel, callback: () => void) => () => void }
  const stopRejoin = reloadOnReconnect ? capable.onRejoin?.(event.channel, schedule) : undefined

  return () => {
    clearTimeout(timer)
    clearTimeout(deadline)
    visibility?.removeEventListener('visibilitychange', resume)
    stopRejoin?.()
    stopStart()
    stopFinish()
    unsubscribe()
  }
}
