import { Link, useForm } from '@inertiajs/react'
import type { FormEvent } from 'react'
import Layout from '../../Layout'
import type { InertiaPages } from '../../types/inertia'
import { routes } from '../../types/routes'

export default function Form({ widget }: InertiaPages['Widgets/Form']) {
  const form = useForm({ name: widget?.name ?? '', notes: widget?.notes ?? '' })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    form.submit(widget ? routes.widgets.update(widget.id) : routes.widgets.store())
  }

  return (
    <Layout>
      <h1>{widget ? 'Edit widget' : 'New widget'}</h1>
      <form onSubmit={submit}>
        <p>
          <label>
            Name <input value={form.data.name} onChange={(e) => form.setData('name', e.target.value)} />
          </label>
          {form.errors.name && <span style={{ color: 'crimson' }}> {form.errors.name}</span>}
        </p>
        <p>
          <label>
            Notes <textarea value={form.data.notes} onChange={(e) => form.setData('notes', e.target.value)} />
          </label>
          {form.errors.notes && <span style={{ color: 'crimson' }}> {form.errors.notes}</span>}
        </p>
        <button type="submit" disabled={form.processing}>
          Save
        </button>{' '}
        <Link href={routes.widgets.index()}>Cancel</Link>
      </form>
    </Layout>
  )
}
