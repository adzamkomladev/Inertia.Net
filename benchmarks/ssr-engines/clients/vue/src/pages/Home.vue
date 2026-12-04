<script setup>
import Layout from '../Layout.vue'

defineProps({ appName: String, features: Array })
</script>

<template>
  <Layout :app-name="appName">
    <section class="hero">
      <h1>Plan the week in one list</h1>
      <p>Todos, projects and reports for small teams.</p>
      <a href="/register" class="button">Start free</a>
    </section>
    <section class="features">
      <article v-for="feature in features" :key="feature.title">
        <h2>{{ feature.title }}</h2>
        <p>{{ feature.body }}</p>
        <a href="/features">Learn more</a>
      </article>
    </section>
  </Layout>
</template>
