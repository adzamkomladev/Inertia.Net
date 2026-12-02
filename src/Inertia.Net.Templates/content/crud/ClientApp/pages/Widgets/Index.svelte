<script lang="ts">
  import { Link, router } from '@inertiajs/svelte'
  import Layout from '../../Layout.svelte'
  import type { InertiaPages } from '../../types/inertia'
  import { routes } from '../../types/routes'

  let { widgets }: InertiaPages['Widgets/Index'] = $props()

  const destroy = (id: number) => {
    if (confirm('Delete this widget?')) router.visit(routes.widgets.destroy(id))
  }
</script>

<Layout>
  <h1>Widgets</h1>
  <p><Link href={routes.widgets.create()}>New widget</Link></p>
  <table>
    <thead>
      <tr>
        <th>Name</th>
        <th>Notes</th>
        <th></th>
        <th></th>
      </tr>
    </thead>
    <tbody>
      {#each widgets as widget (widget.id)}
        <tr>
          <td>{widget.name}</td>
          <td>{widget.notes}</td>
          <td><Link href={routes.widgets.edit(widget.id)}>Edit</Link></td>
          <td><button onclick={() => destroy(widget.id)}>Delete</button></td>
        </tr>
      {/each}
    </tbody>
  </table>
</Layout>
