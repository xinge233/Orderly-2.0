import type { Operation, Reply, Request } from '../../../contracts/internal/desktop'

type Channel = {
  postMessage(m: Request & {id:number;op:string}):void
  addEventListener(t:'message',f:(e:MessageEvent<Reply>)=>void):void
}
const channel = (window as Window & {chrome?:{webview?:Channel}}).chrome?.webview
export const preview = !channel
let serial = 0
const pending = new Map<number,(r:Reply)=>void>()
channel?.addEventListener('message', ({data}) => pending.get(data.id)?.(data))
export function ready(){ channel?.postMessage({ id:0, op:'ready' }) }

export async function send(op:Operation, request: Request = {}):Promise<Reply>{
  const id = ++serial
  if (!channel) return {id, current:null, definition:null}
  return new Promise((resolve,reject)=>{
    const timeout = setTimeout(()=>{ pending.delete(id); reject(new Error('桌面连接超时，请刷新。')) }, 25000)
    pending.set(id, reply=>{clearTimeout(timeout);pending.delete(id);resolve(reply)})
    channel.postMessage({id,op,...request})
  })
}
