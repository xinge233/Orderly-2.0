import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'

export default defineConfig(({mode}) => ({
  define: ['calendar','schedule','files'].includes(mode) ? { 'process.env.NODE_ENV': JSON.stringify('production') } : {},
  plugins: [vue()],
  base: './',
  cacheDir: process.cwd() + '/.dev/cache/vite/' + mode,
  server: { fs: { allow: [process.cwd() + '/framework', process.cwd() + '/modules',
    process.cwd() + '/themes', process.cwd() + '/node_modules', process.cwd() + '/.dev/cache/vite'] } },
  build: ['calendar','schedule','files'].includes(mode) ? {
    outDir: '.dev/build/'+mode+'-ui',
    lib: { entry: mode==='calendar'?'modules/calendar/frontend/index.ts':mode==='schedule'?'modules/calendar/frontend/schedule.ts':'modules/files/frontend/index.ts', formats: ['es'], fileName: () => 'view.js', cssFileName: 'view' }
  } : { outDir: process.cwd() + '/.dev/build/workbench' }
}))
