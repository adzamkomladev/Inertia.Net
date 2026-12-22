<script lang="ts">
  import { Link, useForm } from '@inertiajs/svelte'
  import { untrack } from 'svelte'
  import Layout from '../../Layout.svelte'
  import type { InertiaPages } from '../../types/inertia'
  import { routes } from '../../types/routes'

  let { item }: InertiaPages['Widgets/Form'] = $props()

  const form = useForm(untrack(() => ({ name: item?.name ?? '', notes: item?.notes ?? '' })))
  const submit = (e: SubmitEvent) => {
    e.preventDefault()
    form.submit(item ? routes.widgets.update(item.id) : routes.widgets.store())
  }
</script>

<Layout>
  <h1>{item ? 'Edit widget' : 'New widget'}</h1>
  <form onsubmit={submit}>
    <p>
      <label>Name <input bind:value={form.name} /></label>
      {#if form.errors.name}
        <span style="color: crimson">{form.errors.name}</span>
      {/if}
    </p>
    <p>
      <label>Notes <textarea bind:value={form.notes}></textarea></label>
      {#if form.errors.notes}
        <span style="color: crimson">{form.errors.notes}</span>
      {/if}
    </p>
    <button type="submit" disabled={form.processing}>Save</button>
    <Link href={routes.widgets.index()}>Cancel</Link>
  </form>
</Layout>
