import { Deferred, router } from '@inertiajs/react'
import { useState } from 'react'
import Layout from '../../Layout'
import { routes, type RouteBodiesByMethod } from '../../types/routes'

export function SearchForm() {
  const [name, setName] = useState('')
  return (
    <form onSubmit={event => {
      event.preventDefault()
      const filter = { name } satisfies RouteBodiesByMethod['users.search']['query']
      router.query(routes.users.search(), filter)
    }}>
      <label>Filter users <input value={name} onChange={event => setName(event.target.value)} /></label>
      <button>Search</button>
    </form>
  )
}

export default function Search({ matches, stats }: { matches: { id: number; name: string }[]; stats?: { total: number } }) {
  return (
    <Layout>
      <h1>Matching users</h1>
      <SearchForm />
      <button onClick={() => router.reload({ only: ['matches'] })}>Refresh results</button>
      <ul>{matches.map(user => <li key={user.id} data-testid="match">{user.name}</li>)}</ul>
      <Deferred data="stats" fallback={<p>Counting…</p>}>
        <p data-testid="matches-count">{stats?.total}</p>
      </Deferred>
    </Layout>
  )
}
