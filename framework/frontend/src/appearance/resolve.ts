import type { ThemePack, Profile } from '../../../contracts/public/theme'
import type { Controller, ControllerManifest, ViewManifest } from '../../../contracts/public/resource'
import type { Feature } from '../../../contracts/internal/desktop'

const VARIANT=/^[a-z][a-z0-9-]{0,31}$/
const THEME=/^[a-z][a-z0-9-]{0,47}$/

export function defaults():Profile {
  return {schema:1,global:'',remember:true,auto:true,reduce:false,contrast:false,scale:100,font:'system',
    locks:{},choices:{},last:{},presets:{}}
}

export function validateController(feature:Feature, manifest:Controller<unknown>['manifest']){
  if(!manifest||typeof manifest!=='object')throw new Error(feature.label+' 的前后端接口不兼容')
  const [low,high]=Array.isArray(manifest.tools)?manifest.tools:[]
  if(feature.id!==manifest.id || manifest.viewApi!==1 || !Number.isInteger(feature.toolApi) ||
    !Number.isInteger(low)||!Number.isInteger(high)||feature.toolApi<low||feature.toolApi>high||
    !Array.isArray(manifest.operations) ||
    !manifest.operations.every(op=>Array.isArray(feature.actions)&&feature.actions.some(a=>a.op===op)))
    throw new Error(feature.label+' 的前后端接口不兼容')
  declaredViews(manifest)
}

const text=(value:unknown,fallback:string)=>{
  const raw=typeof value==='string'?value.trim():''
  return (raw||fallback).slice(0,80)
}

/**
 * Normalize a controller's view declaration. Controllers without `views` keep
 * the legacy default/alternate shape; a controller may declare only `default`
 * or any number of uniquely named variants as long as `default` is present.
 */
export function declaredViews(manifest:ControllerManifest):ViewManifest[]{
  if(!manifest||typeof manifest!=='object')throw new Error('视图清单无效')
  const listed:unknown[]=manifest.views==null?[]:manifest.views
  if(manifest.views!=null&&!Array.isArray(listed))throw new Error('视图清单无效')
  const entries:ViewManifest[]=[]
  if(manifest.views==null){
    entries.push({variant:'default',title:text(manifest.defaultTitle,'默认视图')})
    if(typeof manifest.alternateTitle==='string'&&manifest.alternateTitle.trim())
      entries.push({variant:'alternate',title:text(manifest.alternateTitle,'备用视图'),
        ...(typeof manifest.adaptTo==='string'&&THEME.test(manifest.adaptTo)?{match:manifest.adaptTo}:{})})
    return entries
  }
  const seen=new Set<string>()
  for(const raw of listed){
    const entry=(raw&&typeof raw==='object'?raw:{variant:raw}) as Record<string,unknown>
    const variant=entry.variant??entry.id??entry.base
    if(typeof variant!=='string'||!VARIANT.test(variant))throw new Error('视图标识无效')
    if(seen.has(variant))throw new Error('视图标识重复')
    seen.add(variant)
    const fallback=variant==='default'?text(manifest.defaultTitle,'默认视图'):variant
    const view:ViewManifest={variant,title:text(entry.title??entry.label,fallback)}
    if(typeof entry.match==='string'&&THEME.test(entry.match))view.match=entry.match
    if(typeof entry.accent==='string'&&/^#[a-f\d]{6}$/i.test(entry.accent))view.accent=entry.accent
    if(typeof entry.radius==='number'&&Number.isInteger(entry.radius)&&entry.radius>=0&&entry.radius<=28)
      view.radius=entry.radius
    entries.push(view)
  }
  if(!seen.has('default'))throw new Error('视图清单缺少默认视图')
  return entries
}

export function matchesView(module:string,variant:string,api:number,view:{source:string;variant:string;viewApi:number}){
  return view?.source===module && view.variant===variant && api===view.viewApi
}

export function choose(p:Profile,id:string,catalog:ThemePack[]){
  const all=catalog.filter(t=>t.target===id && t.api===1 && typeof t.base==='string' && VARIANT.test(t.base))
  const key=p.global+'/'+id
  const fallback=all.find(t=>t.id===id+'-default')!
  const explicit=p.locks[id] || (p.remember && p.choices[key])
  if(explicit){
    const theme=all.find(t=>t.id===explicit)
    return {theme:theme||fallback, reason:theme?(p.locks[id]?'已锁定':'已记忆'):'原选择不可用，保留偏好'}
  }
  const candidates=p.auto?all.filter(t=>t.match===p.global):[]
  const found=candidates.length===1?candidates[0]:p.remember&&candidates.find(t=>t.id===p.last[key])
  if(found) return {theme:found,reason:'自动匹配'}
  return {theme:fallback,reason:candidates.length>1?'多个适配，请选择':'默认视图'}
}

export function contrast(a:string,b:string){
  function light(color:string){
    const rgb=[1,3,5].map(i=>parseInt(color.slice(i,i+2),16)/255)
      .map(c=>c<=0.04045?c/12.92:((c+.055)/1.055)**2.4)
    return .2126*rgb[0]+.7152*rgb[1]+.0722*rgb[2]+.05
  }
  const ratio=light(a)/light(b)
  return Math.max(ratio,1/ratio)
}
export function accent(color:string|undefined,dark:boolean,high:boolean){
  if(high) return dark?'#ffffff':'#000000'
  const bg=dark?'#202b42':'#f1f5f5'
  return color && /^#[a-f\d]{6}$/i.test(color) && contrast(color,bg)>=4.5 ? color : dark?'#abbfff':'#11685e'
}

function unwrap(value:unknown):unknown{
  return value&&typeof value==='object'&&(value as {__v_isRef?:unknown}).__v_isRef===true
    ?(value as {value:unknown}).value:value
}

/**
 * Conservative release decision for the bundled bindings. Only models whose
 * shape is fully recognized and whose draft/operation flags are idle pass;
 * unknown models never do (controllers can opt in with `canRelease(model)`).
 */
export function canReleaseModel(model:unknown):boolean{
  if(!model||typeof model!=='object')return false
  const m=model as Record<string,unknown>
  const editing=unwrap(m.editing), command=unwrap(m.command), busy=unwrap(m.busy)
  if(typeof editing==='boolean'&&typeof busy==='boolean'&&typeof m.edit==='function'&&
      typeof m.load==='function'&&'form' in m)
    return editing===false&&busy===false
  if(typeof command==='string'&&typeof busy==='boolean'&&typeof m.prepare==='function'&&
      typeof m.apply==='function'&&'rows' in m)
    return command===''&&busy===false
  return false
}

/** Every mounted view guard must answer exactly `true`; errors mean "not yet". */
export function releaseAll(checks:Iterable<()=>boolean>):boolean{
  try{
    for(const check of checks){
      if(typeof check!=='function')return false
      let result:unknown
      try{result=check()}catch{return false}
      if(result!==true)return false
    }
    return true
  }catch{return false}
}
