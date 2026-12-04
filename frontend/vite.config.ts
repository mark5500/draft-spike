import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// The backend (HTTP API, SSE and MCP) runs on :5080; proxying /api keeps the browser same-origin.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      '/api': { target: 'http://localhost:5080', changeOrigin: true },
    },
  },
})
