<script setup lang="ts">
import {computed,onMounted,onActivated,onUnmounted,onErrorCaptured,ref,watch} from 'vue'
import type { ResourceContext } from '../../../contracts/public/resource'
import {active,controllers,resolved,profiles,dark,recoverView,warning,generation,trackView} from './manager'
import {intent,reveal} from './slots'
import {accent,canReleaseModel} from './resolve'

const {id,context}=defineProps<{id:string;context:ResourceContext}>()
const controller=controllers.value[id]
const model=controller.bindings(context)
// A kept-alive view keeps its guard until it really unmounts. Controllers may
// supply a precise check; otherwise only recognized idle models can release.
const untrack=trackView(typeof controller.canRelease==='function'
  ?()=>controller.canRelease!(model)===true
  :()=>canReleaseModel(model))
onUnmounted(untrack)
const chosen=computed(()=>resolved.value[id].theme)
const failed=ref(false)
const style=computed(()=>({
  '--accent': chosen.value.accent?accent(chosen.value.accent,dark.value,profiles.value.contrast):undefined,
  '--radius':chosen.value.radius!=null?chosen.value.radius+'px':undefined
}))
let consumed=0
function accept(){
  const {serial,action,id:source}=intent.value
  if(serial>consumed&&source===id){
    consumed=serial
    if(action==='quick')controller.quick?.(model)
  }
}
watch(generation,()=>{failed.value=false})
defineExpose({refresh:()=>controller.refresh?.(model)})
onMounted(accept)
onActivated(()=>{accept();reveal(id)})
watch(intent,accept)
onErrorCaptured(()=>{
  failed.value=true
  if(chosen.value.base!=='default')void recoverView(id)
  else warning.value='默认视图异常，可以从外观设置或原生安全模式恢复。'
  return false
})
</script>
<template>
  <div :data-variant="chosen.base" :data-module="id" class="resource" :style="style">
    <component v-if="!failed&&active[id]" :is="active[id]" :model="model"/>
    <p v-else role="alert">此视图暂时不可用，其他页面仍可继续使用。</p>
  </div>
</template>
