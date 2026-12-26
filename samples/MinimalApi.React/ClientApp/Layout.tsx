import { Link, usePage } from '@inertiajs/react'
import type { ReactNode } from 'react'
import { routes } from './types/routes'

export default function Layout({ children }: { children: ReactNode }) {
  // appName and flash.success are typed by types/inertia.d.ts, which the app writes from its C# types in Development.
  const { props, flash } = usePage()
  return (
    <div style={{ fontFamily: 'sans-serif', maxWidth: 640, margin: '0 auto', padding: 16 }}>
      <header>
        <strong data-testid="app-name">{props.appName}</strong>
        <nav style={{ display: 'flex', flexWrap: 'wrap', gap: 12, margin: '8px 0' }}>
          <Link href={routes.home()} data-testid="nav-home">Home</Link>
          <Link href={routes.users.index()} prefetch="hover" cacheTags={["users"]} data-testid="nav-users">Users</Link>
          <Link href={routes.contacts.create()} data-testid="nav-contacts">Contacts</Link>
          <Link href={routes.feed.index()} data-testid="nav-feed">Feed</Link>
          <Link href={routes.live.index()} data-testid="nav-live">Live</Link>
          <Link href={routes.login()} data-testid="nav-login">Login</Link>
          <a href="/pwa/field.html">Field Notes</a>
        </nav>
        <div data-testid="flash">{flash.success ?? null}</div>
      </header>
      <main>{children}</main>
    </div>
  )
}
