<script>
  import Layout from '../Layout.svelte'

  let { appName, features } = $props()
</script>

<Layout {appName}>
  <section class="hero">
    <h1>Plan the week in one list</h1>
    <p>Todos, projects and reports for small teams.</p>
    <a href="/register" class="button">Start free</a>
  </section>
  <section class="features">
    {#each features as feature (feature.title)}
      <article>
        <h2>{feature.title}</h2>
        <p>{feature.body}</p>
        <a href="/features">Learn more</a>
      </article>
    {/each}
  </section>
</Layout>
