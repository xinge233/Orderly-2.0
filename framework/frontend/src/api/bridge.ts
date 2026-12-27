import type { Management, Operation, Reply, Request } from '../../../contracts/internal/desktop'

type Channel = {
  postMessage(m: Request & {id:number;op:string}):void
  addEventListener(t:'message',f:(e:MessageEvent<Reply>)=>void):void
}
const channel = (window as Window & {chrome?:{webview?:Channel}}).chrome?.webview
export const preview = !channel
let serial = 0
const pending = new Map<number,(r:Reply)=>void>()
channel?.addEventListener('message', ({data}) => pending.get(data.id)?.(data))
export function onDesktopEvent(handler:(e:{navigate?:string;changed?:boolean})=>void){
  channel?.addEventListener('message',({data})=>{if(!('id' in data))handler(data as {navigate?:string;changed?:boolean})})
}
export function ready(){ channel?.postMessage({ id:0, op:'ready' }) }

export function send(op:Operation, request: Request = {}):Promise<Reply>{
  return exchange(op, request)
}

export async function manage<T>(op: Management, request: Record<string,unknown> = {}, track?: (id:number)=>void):Promise<T> {
  if (!channel) throw new Error('请在桌面版中管理服务。')
  const reply = await exchange(op,request,track)
  if (reply.error) throw new Error(reply.error)
  return reply.data as T
}

async function exchange(op: Operation|Management, request:Request, track?: (id:number)=>void):Promise<Reply>{
  const id = ++serial
  track?.(id)
  if (!channel) return {id, current:null, definition:null}
  return new Promise((resolve,reject)=>{
    const timeout = setTimeout(()=>{ pending.delete(id); reject(new Error('桌面连接超时，请刷新。')) }, ['desk','grant','export','connect','reconnect'].includes(op) ? 180000 : 30000)
    pending.set(id, reply=>{clearTimeout(timeout);pending.delete(id);resolve(reply)})
    const message = {...request,id,op}
    if (JSON.stringify(message).length > 60000) {
      clearTimeout(timeout); pending.delete(id); reject(new Error('请求过长。')); return
    }
    channel.postMessage(message)
  })
}

export function requestsIdle(){return pending.size===0}
