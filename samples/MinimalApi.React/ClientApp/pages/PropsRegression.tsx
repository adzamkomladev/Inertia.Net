import { Deferred, router } from '@inertiajs/react'

type Row = { id: number; title: string }

export default function PropsRegression({ rows, stats }: { rows: Row[]; stats?: { total: number } }) {
  return (
    <>
      <button data-testid="reload-rows" onClick={() => router.reload({ only: ['rows'] })}>Reload</button>
      <Deferred data="stats" fallback={<p>Loading</p>}><p data-testid="early-stats">{stats?.total}</p></Deferred>
      <ul>{rows.map((row) => <li key={row.id} data-testid="held-row">{row.title}</li>)}</ul>
    </>
  )
}
