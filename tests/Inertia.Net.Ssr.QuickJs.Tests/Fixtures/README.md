# QuickJS test fixtures

Checked in so that neither the tests nor `eng/quickjs/build-native.sh` need npm.

- `pages/*.json`: page objects of the hosting probe's `Home` and `Todos/Index` pages (`home`, 25 and 100 todos).
- `<framework>/embedded.js`: the same pages in React 19, Vue 3 and Svelte 5, built as a classic script that sets
  `globalThis.renderInertiaPage(json)` (the package's contract) and `globalThis.renderInertiaPageRaw(json)`, which returns the head
  lines, `<!--inertia-body-->` and the body instead of JSON.
- `<framework>/<page>.html`: the stock Node.js SSR server's output for each page in that raw form, which every QuickJS render must match.

The licenses of the npm packages bundled into the fixtures are in `THIRD-PARTY-NOTICES.md`.
