import { useState } from 'react'
import Layout from '../../Layout'

type User = { id: number | bigint; name: string; email: string }

export default function UsersIndex({ users }: { users: User[] }) {
  const [likes, setLikes] = useState(0) // changes only once the page has hydrated
  return (
    <Layout>
      <h1 data-testid="users-title">Users</h1>
      <ul data-testid="users">
        {users.map((user) => (
          <li key={user.id.toString()} data-user-id={user.id.toString()} data-user-id-type={typeof user.id}>
            {user.name} ({user.email})
          </li>
        ))}
      </ul>
      <button type="button" data-testid="like" onClick={() => setLikes(likes + 1)}>
        Likes: {likes}
      </button>
    </Layout>
  )
}
