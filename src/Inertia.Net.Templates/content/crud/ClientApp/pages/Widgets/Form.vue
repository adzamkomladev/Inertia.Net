<script setup lang="ts">
import { Link, useForm } from '@inertiajs/vue3'
import Layout from '../../Layout.vue'
import type { InertiaPages } from '../../types/inertia'
import { routes } from '../../types/routes'

const props = defineProps<InertiaPages['Widgets/Form']>()

const form = useForm({ name: props.item?.name ?? '', notes: props.item?.notes ?? '' })
const submit = () => form.submit(props.item ? routes.widgets.update(props.item.id) : routes.widgets.store())
</script>

<template>
  <Layout>
    <h1>{{ item ? 'Edit widget' : 'New widget' }}</h1>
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
