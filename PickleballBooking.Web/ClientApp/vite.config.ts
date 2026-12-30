import react from '@vitejs/plugin-react'
import { defineConfig } from 'vitest/config'

// The Razor page at /app loads the built files listed in the manifest; there is no index.html.
export default defineConfig({
  plugins: [react()],
  build: {
    outDir: '../wwwroot/app',
    emptyOutDir: true,
    manifest: 'manifest.json',
    rollupOptions: {
      input: 'src/main.tsx',
    },
  },
  server: {
    port: 5173,
    strictPort: true,
    origin: 'http://localhost:5173',
  },
  test: {
    environment: 'jsdom',
    globals: true,
    setupFiles: ['./src/setupTests.ts'],
  },
})
