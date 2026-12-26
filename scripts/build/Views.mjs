import { build } from 'vite'
import vue from '@vitejs/plugin-vue'
import { resolve } from 'node:path'

const views = [
  ['schedule','default','modules/calendar/themes/default/Schedule.vue'],
  ['files','default','modules/files/themes/default/Explorer.vue'],
  ['schedule','alternate','themes/modules/calendar/river/Timeline.vue'],
  ['files','alternate','themes/modules/files/gallery/Gallery.vue']
]
const output = resolve(process.argv[2])
const selected=views.filter(([source,variant])=>!process.argv[3]||process.argv[3]===source+'/'+variant)
if (!selected.length) throw Error('Unknown view')
for (const [source,variant,entry] of selected) {
  await build({configFile:false,plugins:[vue()],base:'./',build:{
    emptyOutDir:false, outDir:resolve(output,'extensions',source,variant),
    rollupOptions:{external:['vue'],output:{paths:{vue:'/runtime.js'},banner:
      'export const contract='+JSON.stringify({source,variant,viewApi:1,version:'1.0'})+';'}},
    lib:{entry,formats:['es'],fileName:()=> 'view.js',cssFileName:'view'}
  }})
}
