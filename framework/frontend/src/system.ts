import { ref } from 'vue'
import { manage } from './api/bridge'

export interface SystemState {
  offline:boolean
  floating:boolean
  resident:boolean
  canUpdate:boolean
  build:string
  paired:string|null
  message?:string
}
export const desktop=ref<SystemState>()
export async function settings(action='system',fields:Record<string,unknown>={}){
  desktop.value=await manage<SystemState>('desk',{action,...fields})
}
