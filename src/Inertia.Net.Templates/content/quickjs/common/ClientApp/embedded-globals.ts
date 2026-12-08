// Load these before the framework. Embedded engines expose JavaScript built-ins
// and microtasks, with a smaller host API than browsers and Node.js.
import 'core-js/actual/url'
import 'core-js/actual/url-search-params'
import 'core-js/actual/atob'
import 'core-js/actual/btoa'
import 'core-js/actual/queue-microtask'
import 'core-js/actual/structured-clone'

// Inertia tests ordinary page props with instanceof. Leave the real Node APIs
// in place if the bundle is running in the HTTP sidecar.
const globals = globalThis as Record<string, unknown>
for (const name of ['FormData', 'Blob', 'File', 'FileList']) {
  globals[name] ??= class {
    constructor() {
      throw new Error(`${name} instances require browser or Node SSR APIs.`)
    }
  }
}
