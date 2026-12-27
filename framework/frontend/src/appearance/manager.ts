import { computed, nextTick, ref, shallowRef, type Component } from 'vue'
import type { ThemePack, Profile, Installation, Preset, DesktopEntry } from '../../../contracts/public/theme'
import type { Controller } from '../../../contracts/public/resource'
import type { Feature } from '../../../contracts/internal/desktop'
import { manage, preview } from '../api/bridge'
import { choose, defaults, declaredViews, releaseAll, validateController, matchesView, accent } from './resolve'
import { evaluate } from './program'
import { family,initial,shells } from '../../../../themes/global'

type Snapshot={installed:Installation[]; preferences:Profile|null; safe:boolean}
export const profiles=shallowRef(defaults()), installed=shallowRef<Installation[]>([])
export const safe=ref(false), pending=ref(false), warning=ref(''), generation=ref(0)
export const controllers=shallowRef<Record<string,Controller<unknown>>>({})
export const active=shallowRef<Record<string,Component>>({})
export const resolved=shallowRef<Record<string,{theme:ThemePack;reason:string}>>({})
export const skin=shallowRef<ThemePack>(initial)
export const options=computed<Preset>(()=>profiles.value.presets[skin.value.id]??{})
export const visual=computed(()=>family(skin.value)??shells[0])
export const dark=computed(()=>visual.value.dark)
export const other=computed(()=>shells.find(s=>s.dark!==dark.value)?.pack??initial)
export const slots=computed(()=>skin.value.slots??visual.value.pack.slots??[])
export const reduce=computed(()=>profiles.value.reduce||matchMedia('(prefers-reduced-motion: reduce)').matches)
export const layout=computed(()=>options.value.layout??skin.value.layout)
export const variables=computed(()=>({
  '--accent':accent(options.value.accent||skin.value.accent,dark.value,profiles.value.contrast),
  '--radius':(options.value.radius??skin.value.radius??16)+'px',
  '--speed':(options.value.speed??320)+'ms',
  '--text-size':14*profiles.value.scale/100+'px',
  '--user-font':profiles.value.font==='serif'?'"SimSun", "STSong", serif':'"Segoe UI", "Microsoft YaHei UI", sans-serif'
}))
export const catalog=computed<ThemePack[]>(()=>[
  ...shells.map(x=>x.pack),
  ...Object.values(controllers.value).flatMap(({manifest:m})=>declaredViews(m).map(v=>{
    const pack:ThemePack={id:m.id+'-'+v.variant,target:m.id,base:v.variant,api:1,title:v.title,version:'1.0.0'}
    if(v.match)pack.match=v.match
    if(v.accent)pack.accent=v.accent
    if(v.radius!=null)pack.radius=v.radius
    return pack
  })),
  ...installed.value.filter(i=>i.enabled).map(i=>i.pack)
])

// ViewHost registers one guard per mounted module view. The map is keyed by an
// internal token so keep-alive instances stay tracked until they really unmount.
type ReleaseCheck=()=>boolean
const mountedViews=new Map<symbol,ReleaseCheck>()
export function trackView(check:ReleaseCheck){
  const token=Symbol('view')
  mountedViews.set(token,check)
  return ()=>{mountedViews.delete(token)}
}
/**
 * True only when every mounted view reports that releasing it cannot lose an
 * unsaved edit or an operation in flight. Unknown models, missing guards,
 * thrown guards and appearance commits in progress all answer false.
 */
export function canReleaseViews():boolean{
  if(pending.value)return false
  return releaseAll(mountedViews.values())
}

const subscribers=new Set<Parameters<DesktopEntry['subscribe']>[0]>()
export function floating(open:DesktopEntry['open']):DesktopEntry{
  return {slot:'floating',label:'归序',open,subscribe(listener){
    subscribers.add(listener)
    listener({accent:variables.value['--accent'],reduce:reduce.value})
    return ()=>subscribers.delete(listener)
  }}
}

const resource=(id:string,part:string)=>new URL('./extensions/'+id+'/'+part,document.baseURI).href
const read=(url:string)=>import(/* @vite-ignore */url)
let links=new Map<string,HTMLLinkElement>()
async function preload(id:string,base:string,sheets:Map<string,HTMLLinkElement>){
  const path=resource(id,base+'/view.js')
  const key=id+'/'+base
  const view=await read(path)
  if(!view.default||!matchesView(id,base,controllers.value[id].manifest.viewApi,view.contract))
    throw Error('视图接口不兼容')
  let sheet=links.get(key)
  if(!sheet){
    sheet=document.createElement('link')
    sheet.rel='stylesheet';sheet.href=resource(id,base+'/view.css');sheet.media='not all'
    sheet.dataset.view=key
    const candidate=sheet
    await new Promise<void>((resolve,reject)=>{
      const timer=window.setTimeout(()=>failed(),6000)
      function failed(){clearTimeout(timer);candidate.remove();reject(Error('样式加载失败'))}
      candidate.onload=()=>{clearTimeout(timer);resolve()}
      candidate.onerror=failed
      document.head.appendChild(candidate)
    })
  }
  sheets.set(key,sheet)
  return view.default as Component
}

function validate(p:Profile){
  if(p.schema!==1||!['system','serif'].includes(p.font)||![90,100,110,125,150,175,200].includes(p.scale)||
      ![p.locks,p.choices,p.last,p.presets].every(o=>o&&typeof o==='object'&&!Array.isArray(o)))
    throw Error('偏好数据无效')
}
const copy=(p:Profile):Profile=>JSON.parse(JSON.stringify(p))
const forced=new Set<string>()
async function commit(p:Profile,save:boolean,startup=false){
  validate(p)
  const sheets=new Map<string,HTMLLinkElement>()
  const next:typeof active.value={},decisions:typeof resolved.value={}
  const notices:string[]=[]
  let global=catalog.value.find(t=>!t.target&&t.id===p.global)
  if(!global){if(p.global)notices.push('原主题不可用，已恢复内置主题');global=initial;p.global=global.id}
  if(!family(global))throw Error('缺少此主题所需的基础布局')
  const target=await evaluate(global)
  try{
    for(const id of Object.keys(controllers.value)){
      const choice=choose(p,id,catalog.value)
      try{
        if(forced.has(id)) throw Error('视图渲染失败')
        choice.theme=await evaluate(choice.theme)
        next[id]=await preload(id,choice.theme.base,sheets)
        if(choice.reason==='自动匹配'&&p.remember)p.last[p.global+'/'+id]=choice.theme.id
      }catch{
        choice.theme=catalog.value.find(t=>t.id===id+'-default')!
        choice.reason='已回退'
        notices.push(id+' 视图不可用，已尝试默认视图')
        try{ next[id]=await preload(id,'default',sheets) }
        catch{if(!startup&&active.value[id])throw Error('候选组件不完整，保留原组合');notices.push(id+' 缺少可用的视图')}
      }
      decisions[id]=choice
    }
    if(save&&!safe.value&&!preview) await manage('desk',{action:'preferences',value:p})
  }catch(e){
    sheets.forEach((s,k)=>{if(!links.has(k))s.remove()})
    throw e
  }
  const old=links
  const focus=document.activeElement as HTMLElement|null
  const scroll=document.querySelector('.scroll'), top=scroll?.scrollTop??0
  sheets.forEach(sheet=>sheet.media='all')
  links=sheets
  profiles.value=p;skin.value=target;active.value=next;resolved.value=decisions;generation.value++
  warning.value=notices.join('。')
  await nextTick()
  old.forEach((link,k)=>{if(!links.has(k))link.remove()})
  if(focus?.id&&!focus.isConnected)document.getElementById(focus.id)?.focus({preventScroll:true})
  if(scroll)scroll.scrollTop=top
  for(const fn of subscribers)fn({accent:variables.value['--accent'],reduce:reduce.value})
}

let recoverAfterCommit=false
async function run(fn:()=>Promise<void>){
  if(pending.value)return
  pending.value=true
  try{
    await fn()
    while(recoverAfterCommit){
      recoverAfterCommit=false
      await commit(copy(profiles.value),false,true)
    }
  }catch(e){warning.value=(e as Error).message}
  finally{pending.value=false}
}
export function change(edit:(profile:Profile)=>void){
  return run(async()=>{
    const p=copy(profiles.value)
    edit(p)
    if(!p.global)p.global=initial.id
    forced.clear()
    await commit(p,true)
  })
}
export function setPreset(value:Preset){
  return change(p=>p.presets[p.global]={...p.presets[p.global],...value})
}
export function switchTo(id:string){return change(p=>p.global=id)}
export function recoverView(id:string){
  if(forced.has(id))return
  forced.add(id)
  if(pending.value){recoverAfterCommit=true;return}
  return run(()=>commit(copy(profiles.value),false,true))
}
export function packages(action:string,theme?:string){
  return run(async()=>{
    const state=await manage<Snapshot>('desk',{action,theme})
    installed.value=state.installed
    await commit(copy(profiles.value),true)
  })
}
export async function initialize(features:Feature[]){
  const entries:typeof controllers.value={}
  const notices:string[]=[]
  for(const f of features){
    try{
      if(!/^[a-z][a-z0-9-]{0,47}$/.test(f.id))throw Error('非法来源')
      const controller=await read(resource(f.id,'view.js'))
      validateController(f,controller.manifest)
      entries[f.id]=controller
    }catch{notices.push(f.label+' 的视图逻辑不可用，请检查版本')}
  }
  controllers.value=entries
  try{
    const state:Snapshot=preview?{installed:[],safe:false,preferences:null}:await manage('desk',{action:'appearance'})
    installed.value=state.installed;safe.value=state.safe
    await commit(state.preferences??defaults(),false,true)
  }catch{
    installed.value=[];safe.value=true
    await commit(defaults(),false,true)
    notices.push('主题初始化失败，已启用安全外观')
  }
  warning.value=[...notices,warning.value].filter(Boolean).join('。')
}
export function release(){
  links.forEach(link=>link.remove());links.clear();subscribers.clear();mountedViews.clear()
}
