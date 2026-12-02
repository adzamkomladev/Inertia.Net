import { Link, router } from '@inertiajs/react'
import Layout from '../../Layout'
import type { InertiaPages } from '../../types/inertia'
import { routes } from '../../types/routes'

export default function Index({ items }: InertiaPages['Widgets/Index']) {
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
          {items.map((item) => (
            <tr key={item.id}>
              <td>{item.name}</td>
              <td>{item.notes}</td>
              <td>
                <Link href={routes.widgets.edit(item.id)}>Edit</Link>
              </td>
              <td>
                <button onClick={() => destroy(item.id)}>Delete</button>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </Layout>
  )
}
