import type { ThemePack, Profile } from '../../../contracts/public/theme'
import type { Controller } from '../../../contracts/public/resource'
import type { Feature } from '../../../contracts/internal/desktop'

export function defaults():Profile {
  return {schema:1,global:'',remember:true,auto:true,reduce:false,contrast:false,scale:100,font:'system',
    locks:{},choices:{},last:{},presets:{}}
}

export function validateController(feature:Feature, manifest:Controller<unknown>['manifest']){
  const [low,high]=manifest.tools
  if(feature.id!==manifest.id || manifest.viewApi!==1 || !Number.isInteger(feature.toolApi) ||
    !Number.isInteger(low)||!Number.isInteger(high)||feature.toolApi<low||feature.toolApi>high||
    !manifest.operations.every(op=>feature.actions.some(a=>a.op===op)))
    throw new Error(feature.label+' 的前后端接口不兼容')
}

export function matchesView(module:string,variant:string,api:number,view:{source:string;variant:string;viewApi:number}){
  return view?.source===module && view.variant===variant && api===view.viewApi
}

export function choose(p:Profile,id:string,catalog:ThemePack[]){
  const all=catalog.filter(t=>t.target===id && t.api===1 && ['default','alternate'].includes(t.base))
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
