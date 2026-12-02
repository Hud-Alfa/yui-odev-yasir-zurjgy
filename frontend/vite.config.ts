import { readFileSync } from 'node:fs'
import react from '@vitejs/plugin-react'
import type { Plugin } from 'vite'
import { defineConfig } from 'vitest/config'

// API'nin CORS listesinde yalnızca bu origin var; başka porta geçmek yerine hata verilir.
const server = { host: 'localhost', port: 5173, strictPort: true }

// OFL, font dosyasıyla birlikte lisans metninin de dağıtılmasını ister.
const fontLicense: Plugin = {
  name: 'font-license',
  apply: 'build',
  generateBundle() {
    this.emitFile({
      type: 'asset',
      fileName: 'assets/Inter-LICENSE.txt',
      source: readFileSync(new URL('./assets/inter/LICENSE.txt', import.meta.url)),
    })
  },
}

export default defineConfig({
  plugins: [react(), fontLicense],
  server,
  preview: server,
  test: {
    environment: 'jsdom',
    include: ['tests/**/*.test.{ts,tsx}'],
    setupFiles: './tests/setup.ts',
  },
})
