<script lang="ts">
  import { Deferred, router } from '@inertiajs/svelte'

  let { rows, stats }: { rows: { id: number; title: string }[]; stats?: { total: number } } = $props()
</script>

<button data-testid="reload-rows" onclick={() => router.reload({ only: ['rows'] })}>Reload</button>
<Deferred data="stats">
  {#snippet fallback()}<p>Loading</p>{/snippet}
  <p data-testid="early-stats">{stats?.total}</p>
</Deferred>
<ul>
  {#each rows as row (row.id)}
    <li data-testid="held-row">{row.title}</li>
  {/each}
</ul>
