import type {ThemePack} from '../../../contracts/public/theme'

// An approved program computes presentation values only. Never send it a profile or business objects.
export async function evaluate(pack:ThemePack):Promise<ThemePack>{
  if(!pack.program) return pack
  const url=URL.createObjectURL(new Blob([
    '"use strict";const screenInfo=Object.freeze('+JSON.stringify({width:innerWidth,height:innerHeight,hour:new Date().getHours()})+');',
    'postMessage((()=>{',pack.program,'\n})())'
  ],{type:'text/javascript'}))
  let worker:Worker|undefined, timer=0
  try{
    const data=await new Promise<Record<string,unknown>>((resolve,reject)=>{
      worker=new Worker(url,{type:'module'})
      timer=window.setTimeout(()=>reject(Error('主题程序响应超时')),1200)
      worker.onmessage=e=>resolve(e.data)
      worker.onerror=e=>{e.preventDefault();reject(Error('主题程序执行失败'))}
    })
    if(!data || typeof data!=='object'||Array.isArray(data)||
       Object.keys(data).some(k=>!['accent','radius','layout','slots'].includes(k))||
       data.accent!==undefined&&(typeof data.accent!=='string'||!/^#[0-9a-f]{6}$/i.test(data.accent))||
       data.radius!==undefined&&(typeof data.radius!=='number'||!Number.isInteger(data.radius)||data.radius<0||data.radius>28)||
       data.slots!==undefined&&(pack.target||!Array.isArray(data.slots)||!data.slots.includes('home')||
         new Set(data.slots).size!==data.slots.length||data.slots.some(s=>!['banner','home','assistant','toolbar','floating'].includes(s)))||
       data.layout!==undefined&&(pack.target||!['side','top'].includes(String(data.layout))||typeof data.layout!=='string'))
       throw Error('主题程序返回了不允许的参数')
    return {...pack,...data}
  }finally{
    worker?.terminate();clearTimeout(timer);URL.revokeObjectURL(url)
  }
}
