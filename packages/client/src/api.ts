export type Session = { partition: string; token: string; header: string; publicKey?: string; keyId?: string }

export function scoped(base: string, path: string) {
  const root = new URL(base, location.origin)
  const url = new URL(path, root)
  if (root.origin !== location.origin || !root.pathname.endsWith('/') || url.origin !== root.origin ||
      !url.pathname.startsWith(root.pathname) || url.username || url.password || /%2f|%5c/i.test(url.pathname))
    throw new Error('Expected an in-scope URL')
  return url.href
}

export function network(base: string, path: string, init?: RequestInit) {
  return fetch(scoped(base, path), {
    ...init, credentials: 'same-origin', cache: 'no-store', redirect: 'error', signal: AbortSignal.timeout(15000),
  })
}

export class ApiError extends Error {
  constructor(public status: number) { super('PWA request failed (' + status + ')') }
}

export async function session(base: string, partition?: string): Promise<Session> {
  const response = await network(base, 'pwa/session')
  if (!response.ok) throw new ApiError(response.status)
  const info: Session = await response.json()
  if (!info.token || !info.header || !info.partition || (partition && info.partition !== partition)) throw new ApiError(403)
  return info
}

export function headers(info: Session) {
  return { 'X-Pwa-Partition': info.partition, [info.header]: info.token, 'Content-Type': 'application/json' }
}
