// Server-Sent Events transport for Inertia.Net live props (Inertia.Net.Live.Sse on the server).
// Enable it in app.tsx/app.ts with createInertiaApp({ live: sse() }). It uses the browser's EventSource: no client library.
// The channels are part of the stream URL, so the stream reopens (once per change, batched) when a page joins or leaves a channel.
import type { LiveChannel, LiveChannelTransport, LiveOptions } from '@inertiajs/core'

/** The open stream, for tests and diagnostics: close it with stop() to see the transport reconnect. */
export type SseConnection = { readonly state: 'Connected' | 'Connecting' | 'Disconnected'; stop(): void }

export type SseOptions = Omit<LiveOptions, 'transport'> & {
  /** The endpoint path given to app.MapInertiaLiveSse(). */
  url?: string
  /** Called once the transport opens its first stream. */
  onConnection?: (connection: SseConnection) => void
  /** Milliseconds a hidden tab keeps its stream before closing it until shown again (false: never). Default 5000. */
  closeWhenHidden?: number | false
}

// Inertia and liveReload() may both listen on a channel: it is joined once, and every handler gets its events.
type Subscription = { channel: LiveChannel; handlers: Set<(payload: unknown) => void>; joined?: boolean; recovery?: Set<() => void> }

const channelKey = (channel: LiveChannel) => `${channel.type}:${channel.name}`

export function sse({ url = '/inertia-live', onConnection, closeWhenHidden = 5_000, ...options }: SseOptions = {}): LiveOptions {
  const subscriptions = new Map<string, Subscription>()
  let source: EventSource | null = null
  let draining: EventSource | null = null
  let streamChannels = new Set<string>()
  let socketId: string | null = null
  let connected = false
  // A connected stream dropped and EventSource is reconnecting with Last-Event-ID: Inertia hears of the gap only if the server
  // cannot replay what was missed.
  let interrupted = false
  const listeners = new Set<(connected: boolean) => void>()
  let pending = false
  let restartAttempt = 0
  let restartTimer: ReturnType<typeof setTimeout> | undefined
  let reported = false
  let lastEventId = ''
  let paused = false
  let hideTimer: ReturnType<typeof setTimeout> | undefined

  const setConnected = (value: boolean) => {
    if (connected === value) return
    connected = value
    listeners.forEach((listener) => listener(value))
  }

  const connection: SseConnection = {
    get state() {
      return connected && socketId ? 'Connected' : source ? 'Connecting' : 'Disconnected'
    },
    stop() {
      close()
      scheduleRestart()
    },
  }

  const close = () => {
    draining?.close()
    draining = null
    source?.close()
    source = null
    socketId = null
    setConnected(false)
  }

  const scheduleRestart = () => {
    clearTimeout(restartTimer)
    if (subscriptions.size === 0) return
    const delay = Math.min(30_000, 1_000 * 2 ** restartAttempt++)
    restartTimer = setTimeout(open, delay)
  }

  const open = () => {
    clearTimeout(restartTimer)
    if (paused) return // reopened with the current channels when the tab is shown
    const channels = new Set(subscriptions.keys())
    if (source && channels.size === streamChannels.size && [...channels].every((key) => streamChannels.has(key))) return
    streamChannels = channels
    // A connected stream keeps delivering until its replacement is connected, so retained channels miss nothing and Inertia
    // does not have to reload them.
    // Only a stream that has connected can drain; a replacement still connecting is dropped and the earlier stream keeps draining.
    if (source && socketId) {
      draining?.close()
      draining = source
    } else {
      source?.close()
    }
    source = null
    socketId = null
    if (subscriptions.size === 0) {
      // A page swap can drop every subscription for a moment: report the gap, so the next stream's channels reload what it missed.
      draining?.close()
      draining = null
      setConnected(false)
      return
    }

    const query = new URLSearchParams([...subscriptions.keys()].map((key) => ['channel', key]))
    // A new EventSource cannot send Last-Event-ID itself: after a pause, the server reads the id from the URL.
    if (interrupted && lastEventId) query.set('lastEventId', lastEventId)
    const stream = new EventSource(`${url}?${query}`)
    source = stream
    stream.addEventListener('connected', (event) => {
      if (source !== stream) return
      draining?.close()
      draining = null
      const {
        socketId: id,
        refused,
        resumed,
      } = JSON.parse((event as MessageEvent<string>).data) as {
        socketId: string
        refused: string[]
        resumed?: boolean
      }
      socketId = id
      lastEventId = (event as MessageEvent<string>).lastEventId || lastEventId // the stream's starting point
      restartAttempt = 0
      for (const key of refused) console.warn(`Inertia could not subscribe to the live channel "${key}".`)
      // A resumed stream replays the events it missed; any other reconnect reports the gap, and Inertia reloads every live prop.
      if (interrupted && !resumed) setConnected(false)
      interrupted = false
      for (const key of channels) {
        const sub = subscriptions.get(key)
        if (!sub || refused.includes(key)) continue
        if (sub.joined && !connected && !resumed) sub.recovery?.forEach((recover) => recover())
        sub.joined = true
      }
      // Reported after the first connect too: Inertia refreshes live props on a reconnect only after it has seen one connect.
      setConnected(true)
    })
    stream.addEventListener('inertia', (event) => {
      if (source !== stream && draining !== stream) return
      lastEventId = (event as MessageEvent<string>).lastEventId || lastEventId
      const { channel, payload } = JSON.parse((event as MessageEvent<string>).data) as { channel: string; payload: unknown }
      subscriptions.get(channel)?.handlers.forEach((handler) => handler(payload))
    })
    stream.onerror = () => {
      if (draining === stream) {
        draining.close()
        draining = null
        setConnected(false) // the replacement is not connected yet, so events on retained channels can be missed
        return
      }
      if (source !== stream) return
      draining?.close()
      draining = null
      socketId = null
      // EventSource retries a dropped stream itself, sending the last event id; a refused one (403, 400) is closed for good, so try
      // again with a backoff.
      if (stream.readyState === EventSource.CLOSED) {
        setConnected(false)
        source = null
        scheduleRestart()
      } else if (connected) {
        interrupted = true
      }
    }
    if (!reported) {
      reported = true
      onConnection?.(connection)
    }
  }

  // Over HTTP/1.1 a browser allows 6 connections per origin, and each tab's stream holds one, so a 7th tab cannot even load a page.
  // A tab hidden for a while gives its stream back, and resumes from its last event id when it is shown again.
  const pause = () => {
    if (!source) return
    paused = true
    if (connected) interrupted = true
    draining?.close()
    draining = null
    source.close()
    source = null
    socketId = null
  }
  if (closeWhenHidden !== false && typeof document !== 'undefined') {
    const onVisibility = () => {
      clearTimeout(hideTimer)
      if (document.hidden) hideTimer = setTimeout(pause, closeWhenHidden)
      else if (paused) {
        paused = false
        open()
      }
    }
    document.addEventListener('visibilitychange', onVisibility)
    onVisibility()
  }

  // Joins and leaves in one task (Inertia subscribes before it unsubscribes on a visit) reopen the stream once.
  const reopen = () => {
    if (pending) return
    pending = true
    queueMicrotask(() => {
      pending = false
      open()
    })
  }

  const transport: LiveChannelTransport & { onRejoin(channel: LiveChannel, callback: () => void): () => void } = {
    onRejoin(channel, callback) {
      const sub = subscriptions.get(channelKey(channel))
      if (sub) (sub.recovery ??= new Set()).add(callback)
      return () => sub?.recovery?.delete(callback)
    },
    subscribeToChannel(channel, handler) {
      const key = channelKey(channel)
      const isNew = !subscriptions.has(key)
      const subscription = subscriptions.get(key) ?? { channel, handlers: new Set() }
      // A wrapper per call, so the same function subscribed twice is also removed twice.
      const listener = (payload: unknown) => handler(payload)
      subscription.handlers.add(listener)
      subscriptions.set(key, subscription)
      if (isNew) reopen()

      return () => {
        // The channel is left once its last handler goes.
        if (!subscription.handlers.delete(listener) || subscription.handlers.size > 0) return
        subscriptions.delete(key)
        reopen()
      }
    },
    // Read at call time: the socket id changes on every reconnect.
    socketId: () => socketId,
    onStatusChange(callback) {
      const listener = (value: boolean) => callback(value)
      listeners.add(listener)
      return () => {
        listeners.delete(listener)
      }
    },
  }

  return { transport, ...options }
}
