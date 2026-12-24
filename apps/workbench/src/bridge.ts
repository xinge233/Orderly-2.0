export type Operation = 'start'|'read'|'v1'|'v2'|'fault'|'unload'
export type Entry = { id:string; title:string; start:string; end:string; place:string; category:string }
export type Module = { edition:string; generation:number; pid:number }
export type Reply = { id:number; current:Module|null; data?:{module:Module; agenda:{date:string; edition:string; items:Entry[]}}; error?:string }
type Channel = {
  postMessage(m:{id:number;op:string;date:string}):void
  addEventListener(t:'message',f:(e:MessageEvent<Reply>)=>void):void
}
const channel = (window as Window & {chrome?:{webview?:Channel}}).chrome?.webview
export const preview = !channel
let serial = 0
const pending = new Map<number,(r:Reply)=>void>()
channel?.addEventListener('message', ({data}) => pending.get(data.id)?.(data))
export function ready(date:string){ channel?.postMessage({ id:0, op:'ready', date }) }

export async function send(op:Operation, date:string):Promise<Reply>{
  const id = ++serial
  if (!channel) return (await import('./mock')).simulate(id,op,date)
  return new Promise((resolve,reject)=>{
    const timeout = setTimeout(()=>{ pending.delete(id); reject(new Error('桌面连接超时，请刷新。')) }, 25000)
    pending.set(id, reply=>{clearTimeout(timeout);pending.delete(id);resolve(reply)})
    channel.postMessage({id,op,date})
  })
}
