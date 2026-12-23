/// <reference types="vitest/config" />
import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    port: 5173,
    strictPort: true,
    // Same origin for the API and OpenIddict, so the SameSite=Strict session cookie reaches /connect/authorize.
    proxy: {
      '/api': 'http://localhost:5080',
      '/connect': 'http://localhost:5080',
      // The MCP server on the same origin, as Caddy does in production (ADR-0045): it passes this Host on to the API,
      // so a token issued at localhost:5173 (the desktop assistant's) is valid there too.
      '/mcp': 'http://localhost:5070',
    },
  },
  test: {
    globals: true,
    environment: 'jsdom',
    setupFiles: ['./src/test-setup.ts'],
    include: ['src/**/*.test.{ts,tsx}'],
    // The theme tests read the tokens straight from index.css (`?raw`); other CSS stays out of the tests.
    css: { include: [/\/src\/index\.css/] },
  },
})
