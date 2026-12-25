<script setup lang="ts">
import { Deferred, router } from '@inertiajs/vue3'

defineProps<{ rows: { id: number; title: string }[]; stats?: { total: number } }>()
</script>

<template>
  <button data-testid="reload-rows" @click="router.reload({ only: ['rows'] })">Reload</button>
  <Deferred data="stats">
    <template #fallback><p>Loading</p></template>
    <p data-testid="early-stats">{{ stats?.total }}</p>
  </Deferred>
  <ul>
    <li v-for="row in rows" :key="row.id" data-testid="held-row">{{ row.title }}</li>
  </ul>
</template>
