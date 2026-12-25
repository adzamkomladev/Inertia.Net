export default { build: { outDir: 'wwwroot', emptyOutDir: true, rollupOptions: { input: 'src/app.jsx', output: { entryFileNames: 'app.js' } } }, oxc: { jsx: { runtime: 'automatic' } } }
