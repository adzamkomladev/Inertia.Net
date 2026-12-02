<script setup lang="ts">
import { Link, router } from '@inertiajs/vue3'
import Layout from '../../Layout.vue'
import type { InertiaPages } from '../../types/inertia'
import { routes } from '../../types/routes'

defineProps<InertiaPages['Widgets/Index']>()

const destroy = (id: number) => {
  if (confirm('Delete this widget?')) router.visit(routes.widgets.destroy(id))
}
</script>

<template>
  <Layout>
    <h1>Widgets</h1>
    <p><Link :href="routes.widgets.create()">New widget</Link></p>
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
        <tr v-for="item in items" :key="item.id">
          <td>{{ item.name }}</td>
          <td>{{ item.notes }}</td>
          <td><Link :href="routes.widgets.edit(item.id)">Edit</Link></td>
          <td><button @click="destroy(item.id)">Delete</button></td>
        </tr>
      </tbody>
    </table>
  </Layout>
</template>
