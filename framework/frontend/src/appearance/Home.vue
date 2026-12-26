<script setup lang="ts">
import {computed,onMounted,onBeforeUnmount,ref} from 'vue'
import {ArrowRight,ArrowUpRight,Clock3,FolderOpen,ClipboardCheck,Plus, Sparkles} from '@lucide/vue'
import type {Feature} from '../../../contracts/internal/desktop'
import type {SummaryCard,ResourceContext} from '../../../contracts/public/resource'

import {controllers,visual,options,slots} from './manager'
import {assistantDraft} from './slots'
import {manage,preview} from '../api/bridge'
import {sample} from './preview'
const {features}=defineProps<{features:Feature[]}>()
const emit=defineEmits<{navigate:[id:string,action?:string]}>()
const today=new Date()
const greeting=today.getHours()<6?'夜深了':today.getHours()<12?'早上好':today.getHours()<18?'下午好':'晚上好'
const date=today.toLocaleDateString('zh-CN',{month:'long',day:'numeric',weekday:'long'})
onMounted(()=>{window.addEventListener('external-write',loadCards);void loadCards()})
onBeforeUnmount(()=>window.removeEventListener('external-write',loadCards))
const cards=ref<Record<string,SummaryCard>>({})
const items=computed(()=>features.filter(f=>controllers.value[f.id]?.summary&&!options.value.hide?.includes(f.id)))
const waiting=ref<number>()
async function request<T>(action:string,args:Record<string,unknown>={}){
  return preview?sample<T>(action,args):manage<T>('desk',{action,...args})
}
async function loadCards(){
  try{
    const state=await request<{root:string|null;history:{state:string}[]}>('state')
    waiting.value=state.history.filter(c=>['pending','uncertain'].includes(c.state)).length
    await Promise.all(items.value.map(async f=>{
      const context:ResourceContext={
        root:state.root,chooseRoot:async()=>{},
        call:async<T,>(operation:string,args={})=>{
          if(operation!=='list')throw Error('首页摘要仅可读取列表')
          return request<T>('call',{source:f.id,operation,args})
        }
      }
      try{cards.value[f.id]=await controllers.value[f.id].summary!(context)}
      catch{cards.value[f.id]={count:0,lines:[],empty:'无法加载，请检查权限'}}
    }))
  }catch{waiting.value=undefined}
}
</script>
<template>
<section class="desk home">
  <template v-for="slot in slots" :key="slot">
  <div class="hero" v-if="slot==='banner'">
    <component v-if="options.scene!==false" :is="visual.art"/>
    <div class="greeting">
      <div class="eyebrow">{{date}}</div>
      <h1>{{greeting}}</h1>
      <button id="review" @click="emit('navigate','changes')"><ClipboardCheck :size="16"/>{{waiting===undefined?'查看操作记录':waiting?waiting+' 项操作待处理':'没有待处理的操作'}} <ArrowUpRight :size="14"/></button>
    </div>
  </div>
  <form v-if="slot==='assistant'&&options.showAssistant!==false" class="ask" @submit.prevent="emit('navigate','assistant')">
    <Sparkles :size="22"/><input type="text" v-model="assistantDraft" maxlength="4000" aria-label="输入助手指令" placeholder="告诉归序，你想做什么？"/>
    <button type="submit" class="primary" aria-label="前往助手"><ArrowRight :size="19"/></button>
  </form>
  <template v-if="slot==='home'">
  <div class="row heading"><h2>我的工作区</h2><div class="spacer"></div><button class="link" @click="emit('navigate','appearance')">自定义首页</button></div>
  <div class="cards">
    <article v-for="f in items" :key="f.id" :data-summary="f.id">
      <div class="row">
        <span class="symbol"><component :is="f.kind==='filesystem'?FolderOpen:Clock3" :size="20"/></span>
        <h2>{{controllers[f.id].manifest.summary}}</h2>
        <span v-if="cards[f.id]" class="tag">{{cards[f.id].count}}</span><div class="spacer"></div>
        <button :aria-label="'打开'+f.label" class="icon" @click="emit('navigate',f.id)"><ArrowUpRight :size="18"/></button>
      </div>
      <div class="lines" v-if="cards[f.id]?.lines.length">
        <button v-for="(l,i) in cards[f.id].lines" :key="i" @click="emit('navigate',f.id)"><span>{{l.label}}</span><small>{{l.detail}}</small></button>
      </div>
      <p v-else>{{cards[f.id]?.empty??'正在加载…'}}</p>
      <button class="link" @click="emit('navigate',f.id,'quick')">
        <Plus v-if="controllers[f.id].quick" :size="16"/>{{controllers[f.id].manifest.action}}<ArrowRight v-if="!controllers[f.id].quick" :size="15"/>
      </button>
    </article>
  </div>
  </template>
  </template>
</section>
</template>
<style scoped>
.hero{position:relative;overflow:hidden;border-radius:var(--radius);isolation:isolate;background:var(--wash);color:var(--ink)}
.art{position:absolute;inset:0;width:100%;height:100%;z-index:-1}
.greeting{display:flex;flex-direction:column;align-items:flex-start;padding:clamp(26px,3.6vw,46px);gap:14px}
.eyebrow{font-weight:500;letter-spacing:.08em}
.greeting h1{font-size:2.65em;line-height:1.3;letter-spacing:.02em}
.greeting button{padding:7px 13px;background:color-mix(in srgb,var(--surface) 70%,transparent);font-size:.92em;border-radius:24px}
.ask{margin:18px 0;display:flex;align-items:center;gap:12px;border-radius:var(--radius);padding:13px 17px 13px 21px;background:var(--surface);border:1px solid var(--line);color:var(--accent);box-shadow:0 3px 14px #23494008}
.ask:focus-within{outline:2px solid var(--accent)}
.ask input[type=text]{background:none;flex:1;border:0;outline:0;color:var(--ink);padding:7px}
.ask .primary{width:38px;padding:0;border-radius:50%}
.heading{margin:29px 0 13px}
.heading h2{font-size:1.28em}
.cards{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(285px,100%),1fr));gap:18px}
article{display:flex;flex-direction:column;align-items:flex-start;min-height:188px;margin:0;padding:22px}
article .row{width:100%}
article p{margin:auto 0}
article h2{font-size:1.1em}
.symbol{color:var(--accent);background:var(--wash);display:grid;place-items:center;width:36px;height:36px;border-radius:12px}
article>.link{padding:0;min-height:24px}
.lines{margin:12px 0;width:100%;flex:1}
.lines button{padding:9px 0;justify-content:space-between;width:100%}
.lines span{overflow:hidden;white-space:nowrap;text-overflow:ellipsis}
.lines small{flex-shrink:0}
@container (max-width:590px){.art{opacity:.42}.greeting{background:var(--wash)}}
</style>
