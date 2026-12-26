import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'

const entries:Record<string,string>={
  calendar:'modules/calendar/frontend/index.ts',
  schedule:'modules/calendar/frontend/schedule.ts',
  files:'modules/files/frontend/index.ts',
  assistant:'modules/assistant/frontend/index.ts',
  runtime:'scripts/build/vue-runtime.ts'
}
const shared={external:['vue'],output:{paths:{vue:'/runtime.js'}}}
export default defineConfig(({mode}) => ({
  define: entries[mode] ? { 'process.env.NODE_ENV': JSON.stringify('production') } : {},
  plugins: [vue()],
  base: './',
  cacheDir: process.cwd() + '/.dev/cache/vite/' + mode,
  server: { fs: { allow: [process.cwd() + '/framework', process.cwd() + '/modules',
    process.cwd() + '/themes', process.cwd() + '/node_modules', process.cwd() + '/.dev/cache/vite'] } },
  build: entries[mode] ? {
    outDir: '.dev/build/'+mode+'-ui',
    emptyOutDir:false,
    rollupOptions:['schedule','files'].includes(mode)?shared:{},
    lib: { entry: entries[mode], formats: ['es'], fileName: () => mode==='runtime'?'runtime.js':'view.js', cssFileName: 'view' }
  } : { outDir: process.cwd() + '/.dev/build/workbench',rollupOptions:mode==='production'?shared:{} }
}))
