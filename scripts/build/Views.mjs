import { existsSync, readdirSync, readFileSync } from 'node:fs'
import { dirname, isAbsolute, relative, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { build } from 'vite'
import vue from '@vitejs/plugin-vue'

const root=resolve(dirname(fileURLToPath(import.meta.url)),'../..')
const VARIANT=/^[a-z][a-z0-9-]{0,31}$/
const SOURCE=/^[a-z][a-z0-9-]{0,47}$/

/**
 * Discover trusted module views from `modules/<dir>/themes/views.json`.
 * A declaration names its runtime source id via the module's actions.json and
 * resolves each entry relative to the module directory. No variant is built
 * in: adding a view is a module-side declaration only.
 */
export function discoverViews(base=root){
  const directory=resolve(base,'modules')
  if(!existsSync(directory))throw Error('Missing modules directory: '+directory)
  const views=[]
  const sources=new Set()
  const modules=readdirSync(directory,{withFileTypes:true}).filter(entry=>entry.isDirectory())
    .map(entry=>entry.name).sort()
  for(const name of modules){
    const moduleDir=resolve(directory,name)
    const declaration=resolve(moduleDir,'themes','views.json')
    if(!existsSync(declaration))continue
    const actions=resolve(moduleDir,'actions.json')
    if(!existsSync(actions))throw Error(`${name}: themes/views.json requires actions.json beside the module`)
    const source=JSON.parse(readFileSync(actions,'utf8')).id
    if(typeof source!=='string'||!SOURCE.test(source))throw Error(`${name}: invalid module id for views`)
    if(sources.has(source))throw Error(`Duplicate view source: ${source}`)
    sources.add(source)
    let manifest
    try{manifest=JSON.parse(readFileSync(declaration,'utf8'))}
    catch{throw Error(`${name}: themes/views.json is not valid JSON`)}
    if(!manifest||!Array.isArray(manifest.views))throw Error(`${name}: views.json needs a views array`)
    const seen=new Set()
    for(const view of manifest.views){
      const variant=view?.variant
      if(typeof variant!=='string'||!VARIANT.test(variant))throw Error(`${name}: invalid view variant`)
      if(seen.has(variant))throw Error(`${name}: duplicate view variant ${variant}`)
      seen.add(variant)
      if(typeof view.entry!=='string'||!view.entry.trim())throw Error(`${name}: view ${variant} needs an entry`)
      const entry=resolve(moduleDir,view.entry)
      const outside=relative(base,entry)
      if(!outside||outside.startsWith('..')||isAbsolute(outside))throw Error(`${name}: view entry escapes the repository: ${view.entry}`)
      if(!existsSync(entry))throw Error(`${name}: missing view entry ${view.entry}`)
      views.push({source,variant,entry})
    }
    if(!seen.has('default'))throw Error(`${name}: views.json must declare the default view`)
  }
  return views
}

async function main(){
  const outputArg=process.argv[2]
  if(!outputArg)throw Error('Usage: node scripts/build/Views.mjs <outputDir> [source/variant]')
  const output=resolve(outputArg)
  const filter=process.argv[3]||''
  const all=discoverViews()
  const views=filter?all.filter(view=>`${view.source}/${view.variant}`===filter):all
  if(!views.length)throw Error(filter?`Unknown view: ${filter}`:'No module views declared')
  for(const {source,variant,entry} of views){
    await build({configFile:false,plugins:[vue()],base:'./',cacheDir:resolve(output,'.cache'),build:{
      emptyOutDir:false, outDir:resolve(output,'extensions',source,variant),
      rollupOptions:{external:['vue'],output:{paths:{vue:'/runtime.js'},banner:
        'export const contract='+JSON.stringify({source,variant,viewApi:1,version:'1.0'})+';'}},
      lib:{entry,formats:['es'],fileName:()=> 'view.js',cssFileName:'view'}
    }})
  }
}

if(process.argv[1]&&resolve(process.argv[1])===fileURLToPath(import.meta.url))await main()
