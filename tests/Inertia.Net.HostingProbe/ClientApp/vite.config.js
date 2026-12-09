import { createRequire } from "node:module"
import { dirname, join } from "node:path"
// The hosting probe's React pages (PROBE_MODE=ssr): the client build goes to ../wwwroot/build (with a manifest for @vite), the SSR
// bundle to ../ssr/ssr.mjs. The SSR bundle inlines every dependency, so it runs from the publish directory without node_modules.
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

export default defineConfig(({ isSsrBuild, mode }) => {
  if (mode === 'embedded-ssr') {
    const require = createRequire(import.meta.url)
    return {
      publicDir: false,
      plugins: [react()],
      resolve: {
        alias: {
          'react-dom/server': join(dirname(require.resolve('react-dom/package.json')), 'cjs/react-dom-server-legacy.browser.production.js'),
          'core-js': dirname(require.resolve('core-js/package.json')),
        },
      },
      define: { 'process.env.NODE_ENV': JSON.stringify('production') },
      build: {
        lib: { entry: 'src/embedded.jsx', formats: ['iife'], name: 'InertiaSsr', fileName: () => 'embedded.js' },
        outDir: '../ssr',
        emptyOutDir: false,
      },
    }
  }

  return {
    base: '/build/',
    publicDir: false,
    plugins: [react()],
    ssr: { noExternal: true },
    // Production React in the SSR bundle: inlined dependencies are not replaced at runtime, so their dev builds would ship too.
    define: isSsrBuild ? { 'process.env.NODE_ENV': JSON.stringify('production') } : {},
    build: isSsrBuild
      ? { outDir: '../ssr', emptyOutDir: true, rolldownOptions: { output: { entryFileNames: 'ssr.mjs' } } }
      : { outDir: '../wwwroot/build', emptyOutDir: true, manifest: 'manifest.json', rolldownOptions: { input: 'src/app.jsx' } },
  }
})
