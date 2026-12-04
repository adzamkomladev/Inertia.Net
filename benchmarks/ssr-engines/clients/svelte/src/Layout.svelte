<!-- Shared page chrome: 17 elements around every page (same markup as clients/react/src/Layout.jsx). -->
<script>
  let { appName, children } = $props()
</script>

<div class="shell">
  <header>
    <a href="/" class="brand">{appName}</a>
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
  <main>{@render children()}</main>
  <footer>
    <p>{appName} hosting probe</p>
  </footer>
</div>
