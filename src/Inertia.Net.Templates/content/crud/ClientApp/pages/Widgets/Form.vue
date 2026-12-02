<script setup lang="ts">
import { Link, useForm } from '@inertiajs/vue3'
import Layout from '../../Layout.vue'
import type { InertiaPages } from '../../types/inertia'
import { routes } from '../../types/routes'

const props = defineProps<InertiaPages['Widgets/Form']>()

const form = useForm({ name: props.widget?.name ?? '', notes: props.widget?.notes ?? '' })
const submit = () => form.submit(props.widget ? routes.widgets.update(props.widget.id) : routes.widgets.store())
</script>

<template>
  <Layout>
    <h1>{{ widget ? 'Edit widget' : 'New widget' }}</h1>
    <form @submit.prevent="submit">
      <p>
        <label>Name <input v-model="form.name" /></label>
        <span v-if="form.errors.name" style="color: crimson"> {{ form.errors.name }}</span>
      </p>
      <p>
        <label>Notes <textarea v-model="form.notes" /></label>
        <span v-if="form.errors.notes" style="color: crimson"> {{ form.errors.notes }}</span>
      </p>
      <button type="submit" :disabled="form.processing">Save</button>
      <Link :href="routes.widgets.index()">Cancel</Link>
    </form>
  </Layout>
</template>
