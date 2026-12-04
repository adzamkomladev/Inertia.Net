<!-- The todo list: about 27 elements per row (same markup as clients/react/src/pages/Todos/Index.jsx). -->
<script setup>
import Layout from '../../Layout.vue'

defineProps({ appName: String, auth: Object, todos: Array, pagination: Object, filters: Object })
const priorities = ['Low', 'Normal', 'High']
</script>

<template>
  <Layout :app-name="appName">
    <h1>Todos</h1>
    <p>Signed in as {{ auth.email }}</p>
    <form>
      <input type="search" name="search" :value="filters.search" aria-label="Search" />
      <select name="status" :value="filters.status" aria-label="Status">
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
        <tr v-for="todo in todos" :key="todo.id" :class="todo.done ? 'done' : undefined">
          <td><input type="checkbox" :checked="todo.done" readonly :aria-label="`Done: ${todo.title}`" /></td>
          <td>
            <a :href="`/todos/${todo.id}`">{{ todo.title }}</a>
            <p class="note">{{ todo.note }}</p>
          </td>
          <td>
            <ul class="tags">
              <li v-for="tag in todo.tags" :key="tag"><span>{{ tag }}</span></li>
            </ul>
          </td>
          <td>
            <span class="avatar">{{ todo.assignee.slice(0, 2).toUpperCase() }}</span>
            <span>{{ todo.assignee }}</span>
          </td>
          <td><time :datetime="todo.dueAt">{{ todo.dueAt.slice(0, 10) }}</time></td>
          <td><span :class="`priority p${todo.priority}`">{{ priorities[todo.priority] }}</span></td>
          <td><span class="progress"><span :style="{ width: `${todo.progress}%` }" /></span></td>
          <td>
            <button type="button">Edit</button>
            <button type="button">Delete</button>
          </td>
        </tr>
      </tbody>
    </table>
    <nav aria-label="Pagination">
      <a :href="`/todos?page=${pagination.page - 1}`">Previous</a>
      <span>Page {{ pagination.page }} of {{ Math.ceil(pagination.total / pagination.perPage) }}</span>
      <a :href="`/todos?page=${pagination.page + 1}`">Next</a>
    </nav>
  </Layout>
</template>
