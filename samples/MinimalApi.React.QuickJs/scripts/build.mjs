// npm run build: the client bundle (wwwroot/build) and the embedded SSR bundle (ssr/embedded.js) that QuickJS runs.
import { spawnSync } from 'node:child_process'

const run = (cmd) => {
  const { status } = spawnSync(cmd, { stdio: 'inherit', shell: true })
  if (status) process.exit(status)
}

run('tsc --noEmit')
run('vite build')
run('vite build -c vite.embedded.config.ts')
