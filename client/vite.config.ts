import { defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react'

// Разрезка тяжёлых зависимостей на отдельные чанки: antd и графики нужны не всем
// страницам, а общие чанки кэшируются браузером независимо от кода приложения.
function manualChunks(id: string): string | undefined {
  if (!id.includes('node_modules')) return undefined

  if (
    id.includes('antd') ||
    id.includes('rc-') ||
    id.includes('@ant-design') ||
    id.includes('dayjs')
  ) {
    return 'antd'
  }

  if (
    id.includes('recharts') ||
    id.includes('d3-') ||
    id.includes('victory-vendor') ||
    id.includes('react-smooth')
  ) {
    return 'charts'
  }

  if (id.includes('@phosphor-icons')) return 'icons'

  return 'vendor'
}

export default defineConfig({
  plugins: [react()],
  build: {
    rollupOptions: {
      output: { manualChunks },
      onwarn(warning, warn) {
        const warningId = warning.id?.replaceAll('\\', '/')
        const isZodAnnotationWarning =
          warning.code === 'INVALID_ANNOTATION' &&
          warningId?.includes('/node_modules/zod/v4/core/')

        if (!isZodAnnotationWarning) warn(warning)
      },
    },
  },
  server: {
    proxy: {
      '/api': {
        target: 'http://localhost:5288',
        changeOrigin: true,
      },
    },
  },
  test: {
    globals: true,
    environment: 'jsdom',
    setupFiles: ['./src/setupTests.ts'],
    include: ['src/**/*.test.{ts,tsx}'],
  },
})
