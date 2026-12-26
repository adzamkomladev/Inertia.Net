import path from 'node:path'
import { createECDH } from 'node:crypto'
import { defineConfig } from '@playwright/test'

// One spec suite, three samples: SAMPLE=react|vue|svelte (see samples/README.md for the contract they all implement); SAMPLE=react-quickjs
// runs specs/quickjs.spec.ts against the QuickJS sample.
const samples = {
  react: { dir: 'MinimalApi.React', port: 5101 },
  vue: { dir: 'Mvc.Vue', port: 5102 },
  svelte: { dir: 'FastEndpoints.Svelte', port: 5103 },
  // In-process SSR with QuickJS: only specs/quickjs.spec.ts (the sample has two pages, not the contract of samples/README.md).
  'react-quickjs': { dir: 'MinimalApi.React.QuickJs', port: 5104 },
}
const name = (process.env.SAMPLE ?? 'react') as keyof typeof samples
const sample = samples[name]
if (!sample) throw new Error(`Unknown SAMPLE '${name}'. Use react, vue, svelte or react-quickjs.`)

const baseURL = `http://localhost:${sample.port}`
const sampleDir = path.resolve(import.meta.dirname, '../../samples', sample.dir)
// LIVE_BACKPLANE=redis|postgres starts the sample a second time on another port; live-scale.spec.ts publishes on one, watches the other.
const secondURL = process.env.LIVE_BACKPLANE ? `http://localhost:${sample.port + 100}` : undefined
if (secondURL) process.env.E2E_SECOND_URL = secondURL
// Ephemeral enrollment keys only. Never use developer push credentials or send to an external provider.
const vapid = createECDH('prime256v1')
vapid.generateKeys()
const server = (url: string) => ({
  // With INERTIA_SSR=1 the react sample starts the Node SSR server itself (o.Ssr.UseNodeProcess()).
  // Two instances must not build the same project at once: with a second one, build the sample first (dotnet build -c Release).
  command: `dotnet run --project "${sampleDir}" -c Release --no-launch-profile${secondURL ? ' --no-build' : ''} --urls ${url}`,
  url,
  env: {
    ...process.env, E2E: '1',
    Push__PublicKey: vapid.getPublicKey().toString('base64url'),
    Push__PrivateKey: Buffer.from(vapid.getPrivateKey('hex').padStart(64, '0'), 'hex').toString('base64url'),
    Push__Subject: 'mailto:local@example.invalid',
  } as Record<string, string>,
  reuseExistingServer: !process.env.CI,
  timeout: 120_000,
})

// The frontend must already be built (npm run build in the sample; INERTIA_SSR=1 also builds the SSR bundle).
export default defineConfig({
  testDir: './specs',
  workers: 1, // the samples keep in-memory state that the specs reset
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [['github'], ['html', { open: 'never' }]] : 'list',
  use: { baseURL, trace: 'retain-on-failure' },
  projects: process.env.PWA_BROWSERS
    ? (['chromium', 'firefox', 'webkit'] as const).map(browserName => ({ name: browserName, testMatch: '**/pwa.spec.ts', use: { browserName } }))
    : [{ name: 'chromium', use: { browserName: 'chromium' } }],
  webServer: secondURL ? [server(baseURL), server(secondURL)] : [server(baseURL)],
})
