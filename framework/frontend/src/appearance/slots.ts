import { ref, shallowRef } from 'vue'
import { controllers, reduce, visual } from './manager'

// Public events carry no tool parameters or user content.
export const intent=shallowRef<{id:string;action:string;serial:number}>({id:'',action:'',serial:0})
export const pulse=ref(0)
export const dirty=ref(0)
export const assistantDraft=ref('')
export function requestAction(id:string,action:string){
  intent.value={id,action,serial:intent.value.serial+1}
}
export function reveal(id:string){
  if(!reduce.value && controllers.value[id]?.manifest.event==='reveal' &&
      visual.value.pack.event==='reveal') pulse.value++
}
