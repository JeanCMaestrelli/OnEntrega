import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'
import { existsSync, readFileSync } from 'node:fs'
import { fileURLToPath, URL } from 'node:url'

const certificate = fileURLToPath(new URL('../../work/https/localhost.pfx', import.meta.url))
const password = fileURLToPath(new URL('../../work/https/password.txt', import.meta.url))

export default defineConfig({
  plugins: [vue()],
  build: {
    // This directory contains only generated frontend files and is ignored by Git.
    outDir: '../backend/OnEntrega.Api/wwwroot',
    emptyOutDir: true,
  },
  server: {
    host: 'localhost', port: 5173, strictPort: true,
    https: existsSync(certificate) && existsSync(password)
      ? { pfx: readFileSync(certificate), passphrase: readFileSync(password, 'utf8').trim() }
      : undefined,
    proxy: { '/api': { target: 'https://localhost:7241', changeOrigin: true, secure: false, ws: true } },
  },
})
