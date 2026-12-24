import type { Operation, Module, Reply, Entry } from './bridge'
let current:Module|null=null
let generation=0
export async function simulate(id:number, op:Operation, date:string):Promise<Reply>{
  await new Promise(resolve=>setTimeout(resolve,120))
  if(op==='fault') return {id,current,error:'候选模块的 calendar_agenda 契约不匹配。'}
  if(op==='unload') current=null
  if(['start','v1','v2'].includes(op))
    current={edition:op==='v2'?'2.0':'1.0',generation:++generation,pid:0}
  if(!current) return {id,current}
  const items:Entry[]=[
    {id:'focus',title:'整理设计灵感',start:'09:00',end:'09:45',place:'个人工作区',category:'专注'},
    {id:'sync',title:'归序 · 设计评审',start:'10:30',end:'11:30',place:'松木会议室',category:'会议'},
    {id:'read',title:'阅读与笔记',start:'14:00',end:'15:30',place:'图书馆',category:'专注'},
    {id:'walk',title:'沿河慢跑',start:'18:00',end:'18:40',place:'滨河步道',category:'生活'}
  ]
  if(current.edition==='2.0') items.push({id:'review',title:'晚间复盘',start:'20:30',end:'20:50',place:'个人工作区',category:'生活'})
  return {id,current,data:{module:current,agenda:{date,edition:current.edition,items}}}
}
