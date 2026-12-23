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
      // The MCP server on the same origin, as Caddy does in production (ADR-0045). The MCP server passes the Host it is
      // called with on to the API, and OpenIddict checks a token's issuer against it. The two entries above rewrite the
      // Host to the API's (a string target sets changeOrigin), so tokens issued here name localhost:5080: send that
      // Host. (An Mcp:PublicHost set in dev must then be localhost:5080 too.)
      '/mcp': { target: 'http://localhost:5070', headers: { host: 'localhost:5080' } },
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
