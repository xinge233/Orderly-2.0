import type { Feature } from '../../../contracts/internal/desktop'

export async function sample<T>(action:string, fields:Record<string,unknown>={}):Promise<T>{
  if(action==='state')return {root:'示例工作目录',tools:[],packages:[],history:[],configured:false} as T
  if(action!=='call')throw Error('预览模式不会执行管理指令。')
  const {source,operation}=fields
  const args=fields.args as Record<string,unknown>
  const module=await import(/* @vite-ignore */new URL('./extensions/'+source+'/preview.js',document.baseURI).href)
  return module.sample(operation,args)
}
export async function previewFeatures():Promise<Feature[]>{
  const url=new URL('./extensions/fixtures.js',document.baseURI).href
  return (await import(/* @vite-ignore */url)).features
}
