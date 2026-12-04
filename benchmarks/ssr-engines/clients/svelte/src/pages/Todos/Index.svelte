<!-- The todo list: about 27 elements per row (same markup as clients/react/src/pages/Todos/Index.jsx). -->
<script>
  import Layout from '../../Layout.svelte'

  let { appName, auth, todos, pagination, filters } = $props()
  const priorities = ['Low', 'Normal', 'High']
</script>

<Layout {appName}>
  <h1>Todos</h1>
  <p>Signed in as {auth.email}</p>
  <form>
    <input type="search" name="search" value={filters.search} aria-label="Search" />
    <select name="status" value={filters.status} aria-label="Status">
      <option value="all">All</option>
      <option value="open">Open</option>
      <option value="done">Done</option>
    </select>
    <button type="submit">Filter</button>
  </form>
  <table>
    <thead>
      <tr>
        <th>Done</th><th>Title</th><th>Tags</th><th>Assignee</th><th>Due</th><th>Priority</th><th>Progress</th><th>Actions</th>
      </tr>
    </thead>
    <tbody>
      {#each todos as todo (todo.id)}
        <tr class={todo.done ? 'done' : undefined}>
          <td><input type="checkbox" checked={todo.done} readonly aria-label={`Done: ${todo.title}`} /></td>
          <td>
            <a href={`/todos/${todo.id}`}>{todo.title}</a>
            <p class="note">{todo.note}</p>
          </td>
          <td>
            <ul class="tags">
              {#each todo.tags as tag (tag)}
                <li><span>{tag}</span></li>
              {/each}
            </ul>
          </td>
          <td>
            <span class="avatar">{todo.assignee.slice(0, 2).toUpperCase()}</span>
            <span>{todo.assignee}</span>
          </td>
          <td><time datetime={todo.dueAt}>{todo.dueAt.slice(0, 10)}</time></td>
          <td><span class={`priority p${todo.priority}`}>{priorities[todo.priority]}</span></td>
          <td><span class="progress"><span style:width={`${todo.progress}%`}></span></span></td>
          <td>
            <button type="button">Edit</button>
            <button type="button">Delete</button>
          </td>
        </tr>
      {/each}
    </tbody>
  </table>
  <nav aria-label="Pagination">
    <a href={`/todos?page=${pagination.page - 1}`}>Previous</a>
    <span>Page {pagination.page} of {Math.ceil(pagination.total / pagination.perPage)}</span>
    <a href={`/todos?page=${pagination.page + 1}`}>Next</a>
  </nav>
</Layout>
