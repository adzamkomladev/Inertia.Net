import { Link, usePage } from '@inertiajs/react'
import type { ReactNode } from 'react'

export default function Layout({ children }: { children: ReactNode }) {
  const { props } = usePage<{ appName: string }>()
  return (
    <div style={{ fontFamily: 'sans-serif', maxWidth: 640, margin: '0 auto', padding: 16 }}>
      <header>
        <strong data-testid="app-name">{props.appName}</strong>
        <nav style={{ display: 'flex', gap: 12, margin: '8px 0' }}>
          <Link href="/" data-testid="nav-home">Home</Link>
          <Link href="/users" data-testid="nav-users">Users</Link>
        </nav>
      </header>
      <main>{children}</main>
    </div>
  )
}
