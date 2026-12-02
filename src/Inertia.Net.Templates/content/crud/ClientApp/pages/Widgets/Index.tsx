import { Link, router } from '@inertiajs/react'
import Layout from '../../Layout'
import type { InertiaPages } from '../../types/inertia'
import { routes } from '../../types/routes'

export default function Index({ widgets }: InertiaPages['Widgets/Index']) {
  const destroy = (id: number) => {
    if (confirm('Delete this widget?')) router.visit(routes.widgets.destroy(id))
  }

  return (
    <Layout>
      <h1>Widgets</h1>
      <p>
        <Link href={routes.widgets.create()}>New widget</Link>
      </p>
      <table>
        <thead>
          <tr>
            <th>Name</th>
            <th>Notes</th>
            <th />
            <th />
          </tr>
        </thead>
        <tbody>
          {widgets.map((widget) => (
            <tr key={widget.id}>
              <td>{widget.name}</td>
              <td>{widget.notes}</td>
              <td>
                <Link href={routes.widgets.edit(widget.id)}>Edit</Link>
              </td>
              <td>
                <button onClick={() => destroy(widget.id)}>Delete</button>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </Layout>
  )
}
