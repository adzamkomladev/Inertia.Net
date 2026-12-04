<!-- Shared page chrome: 17 elements around every page (same markup as clients/react/src/Layout.jsx). -->
<script setup>
defineProps({ appName: String })
</script>

<template>
  <div class="shell">
    <header>
      <a href="/" class="brand">{{ appName }}</a>
      <nav>
        <ul>
          <li><a href="/">Home</a></li>
          <li><a href="/todos">Todos</a></li>
          <li><a href="/projects">Projects</a></li>
          <li><a href="/reports">Reports</a></li>
          <li><a href="/settings">Settings</a></li>
        </ul>
      </nav>
    </header>
    <main><slot /></main>
    <footer>
      <p>{{ appName }} hosting probe</p>
    </footer>
  </div>
</template>
