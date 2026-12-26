<script setup lang="ts">
import { ref, computed, onMounted, onBeforeUnmount, nextTick } from 'vue'
import Desk from './Desk.vue'
import type { Feature } from '../../contracts/internal/desktop'
import { Clock3, FolderOpen, Sparkles, ShieldCheck, ArchiveRestore, PackageOpen } from '@lucide/vue'
import Management from "./Management.vue"
import { Wrench, Cable, PanelsTopLeft, Blocks, History, ChevronRight, RefreshCw, Monitor, RotateCw,
  ArrowLeftRight, Power, ShieldAlert, X, Check, CircleAlert, ArrowUpRight } from '@lucide/vue'
import { send, ready, preview } from './api/bridge'
import type { Active, Definition, Operation } from '../../contracts/internal/desktop'
import type { JsonValue, ModuleContext, MountedView, ModuleView } from '../../contracts/public/view'

const definition = ref<Definition|null>(null)
const current = ref<Active|null>(null)
const container = ref<HTMLElement>()
const features = ref<Feature[]>([])
const activeFeature = computed(()=>features.value.find(f=>f.id===page.value))
const pages = [
  {id:'assistant',name:'智能助手',icon:Sparkles},
  {id:'changes',name:'操作与恢复',icon:ArchiveRestore},
  {id:'access',name:'权限设置',icon:ShieldCheck},
  {id:'packages',name:'扩展安装',icon:PackageOpen}
]
const nav = computed(() => [
  ...features.value.map(f=>({id:f.id,name:f.label,icon:f.kind==='filesystem'?FolderOpen:Clock3})),
  ...(!preview ? pages : []),
  {id:'workspace', name:definition.value?'只读示例':'工作台', icon:PanelsTopLeft},
  {id:'modules', name:'模块管理', icon:Blocks},
  {id:'tools', name:'工具目录', icon:Wrench},
  {id:'services', name:'MCP 服务', icon:Cable},
  {id:'history', name:'运行记录', icon:History}
])
const page = ref('workspace')
const busy = ref(false), error = ref(''), lastDuration = ref(0)
const log = ref<{time:string;action:string;detail:string;duration:number;failed:boolean}[]>([])
const target = computed(() => {
  const versions = definition.value?.editions ?? []
  const index = versions.findIndex(v => v === current.value?.edition)
  return versions[(index + 1) % versions.length]
})
let view: MountedView | undefined
let stylesheet: HTMLLinkElement | undefined

function record(action:string, detail:string, start:number, failed=false) {
  lastDuration.value = Math.round(performance.now()-start)
  log.value.unshift({time:new Date().toLocaleTimeString('zh-CN',{hour12:false}),
    action, detail, duration:lastDuration.value, failed})
  log.value.length = Math.min(100,log.value.length)
}

function context(active:Active): ModuleContext {
  return Object.freeze({
    preview, edition:active.edition, manage:() => { page.value='modules' },
    async call(tool:string, args:Record<string,JsonValue>) {
      const start = performance.now()
      try {
        const generation = active.generation
        if ((tool !== definition.value?.tool && !definition.value?.additionalTools?.includes(tool)) || generation !== current.value?.generation)
          throw new Error('工具不可用。')
        const reply = await send('read',{tool,args,generation})
        if (reply.error) throw new Error(reply.error)
        if (!reply.data || reply.data.module.generation !== generation ||
            reply.current?.generation !== generation || current.value?.generation !== generation)
          throw new Error('响应已过期。')
        record(tool, 'v'+active.edition, start)
        return reply.data.result
      } catch(e) {
        record(tool, String(e), start, true)
        throw e
      }
    }
  })
}

function detach() {
  view?.dispose()
  view = undefined
  stylesheet?.remove()
  stylesheet = undefined
}

async function render(active:Active) {
  const bindings = context(active)
  if (!view) {
    const id = definition.value!.id
    if (!/^[a-z][a-z0-9-]{0,63}$/.test(id)) throw new Error('模块标识无效。')
    const base = new URL('./extensions/'+id+'/',document.baseURI)
    const link = document.createElement('link')
    stylesheet = link
    link.rel = 'stylesheet'
    link.href = new URL('view.css',base).href
    const style = new Promise<void>((resolve,reject) => {
      link.onload = () => resolve()
      link.onerror = () => reject(new Error('模块样式加载失败。'))
      document.head.append(link)
    })
    const url = new URL('view.js',base).href
    try {
      const [entry] = await Promise.all([import(/* @vite-ignore */ url) as Promise<ModuleView>,style])
      view = entry.mount(container.value!,bindings)
    } catch(e) { detach(); throw e }
  }
  await view.refresh(bindings)
}

const labels = { start:'启动工作台', switch:'加载版本', fault:'检查不兼容版本', unload:'卸载模块', read:'刷新' }
async function invoke(op: Operation) {
  if (busy.value) return
  busy.value = true
  error.value = ''
  const start = performance.now()
  try {
    if (op !== 'read') {
      const reply = await send(op,op === 'switch' ? {version:target.value} : {})
      if(op==='start'){
        features.value = reply.features ?? []
        page.value = features.value[0]?.id ?? 'workspace'
      }
      definition.value = reply.definition
      current.value = reply.current
      if (reply.error) throw new Error(reply.error)
    }
    if (!current.value) detach()
    else if (op === 'read' && view) await view.refresh()
    else await render(current.value)
  } catch(e) {
    error.value = e instanceof Error ? e.message : '操作失败'
  } finally {
    record(labels[op],error.value || (current.value ? 'v'+current.value.edition : '无运行中的模块'),start,!!error.value)
    busy.value = false
  }
  if (op === 'start' && !error.value) { await nextTick(); requestAnimationFrame(ready) }
}

onMounted(() => invoke('start'))
onBeforeUnmount(detach)
</script>

<template>
<div class="layout" :aria-busy="busy">
  <aside>
    <div class="brand">
      <svg width="34" height="34" viewBox="0 0 36 36" fill="none" aria-hidden="true">
        <rect width="36" height="36" rx="11" fill="#5144cc"/>
        <path d="M8 13 18 7l10 6-10 6z" fill="white"/>
        <path d="m8 18 10 6 10-6M8 23l10 6 10-6" stroke="white" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"/>
      </svg>
      <b>归序</b><span>2.0</span>
    </div>
    <p class="caption">工作空间</p>
    <nav><button v-for="n in nav" :key="n.id" :id="n.id" :class="{active:n.id===page}" @click="page=n.id">
      <component :is="n.icon" :size="18"/>{{n.name}}
    </button></nav>
    <div class="bottom"><Monitor :size="17"/><div>{{preview?'浏览器预览':'本地工作台'}}<small>{{preview?'模拟数据':'Windows · P2'}}</small></div></div>
  </aside>

  <main>
    <header>
      <span>工作空间</span><ChevronRight :size="14"/><strong>{{nav.find(n=>n.id===page)?.name}}</strong>
      <div class="spacer"></div>
      <span class="sample">{{preview?'模拟预览':page==='workspace'?'示例数据':'本机工作区'}}</span>
      <button v-if="page==='workspace'" class="icon refresh" title="刷新视图" :disabled="busy||!current" @click="invoke('read')"><RefreshCw :class="{spin:busy}" :size="16"/></button>
    </header>
    <div class="scroll">
      <div v-if="error" role="alert"><CircleAlert :size="17"/>{{error}}<button class="icon" aria-label="关闭提示" @click="error=''"><X :size="16"/></button></div>
      <div v-show="page==='workspace'" ref="container"></div>
      <section v-if="page==='workspace' && !current && !busy" class="panel">
        <h1>{{definition ? '模块已卸载' : '工作台已就绪'}}</h1>
        <p v-if="!definition" id="empty">当前未安装内置模块。你可以查看模块管理和本次运行记录。</p>
        <button v-else class="primary" @click="invoke('switch')">加载{{definition.title}}</button>
      </section>
      <section v-if="page==='modules'" class="panel" :data-edition="current?.edition">
        <h1>模块管理</h1><p>切换服务版本时，工作台保持打开。</p>
        <p v-if="!definition">当前没有带视图的内置模块。</p>
        <template v-else>
        <article>
          <div class="row"><span class="badge"><PanelsTopLeft :size="20"/></span><h2>{{definition.title}}</h2><span class="tag">只读</span><div class="spacer"></div><span class="status" :class="{off:!current}">{{busy?'处理中':current?'已加载':'已卸载'}}</span></div>
          <dl><dt>当前版本</dt><dd>{{current?'v'+current.edition:'—'}}</dd><dt>工具</dt><dd>{{definition.tool}}</dd><dt>进程 ID</dt><dd>{{current?.pid||'—'}}</dd><dt>加载代次</dt><dd>{{current?.generation??'—'}}</dd><dt>上次操作耗时</dt><dd>{{lastDuration}} ms</dd></dl>
          <p>{{definition.description}}</p>
          <div class="row" v-if="current">
            <button class="primary" v-if="definition.editions.length>1" id="switch" :disabled="busy" @click="invoke('switch')"><ArrowLeftRight :size="16"/>切换至 v{{target}}</button>
            <button class="border" id="unload" :disabled="busy" @click="invoke('unload')"><Power :size="16"/>卸载</button>
            <button class="link" @click="page='workspace'">查看视图<ArrowUpRight :size="16"/></button>
          </div>
          <button v-else id="load" class="primary" :disabled="busy" @click="invoke('switch')"><RotateCw :size="16"/>加载 v{{target}}</button>
        </article>
        <article><h3><ShieldAlert :size="18"/>失败恢复测试</h3>
          <p>尝试加载一份缺少声明工具的候选包。预检应拒绝它，并保留当前版本。</p>
          <button class="border" id="fault" :disabled="busy||!current" @click="invoke('fault')">测试不兼容版本</button>
        </article>
        </template>
      </section>
      <Desk v-if="activeFeature || pages.some(p=>p.id===page)" :key="page" :page="page" :feature="activeFeature" />
      <Management v-else-if="page!=='workspace'" :key="page" :page="page" :revision="current?.generation" />
      <section v-if="page==='history'" class="panel">
        <h2>工作台操作</h2><p>本次启动的最近 100 条操作，关闭后清空。</p>
        <article class="logs"><div class="row" v-for="(l,i) in log" :key="i">
          <CircleAlert v-if="l.failed" :size="16" color="#b54b34"/><Check v-else :size="16" color="#19866a"/>
          <span>{{l.time}}</span><div><b>{{l.action}}</b><small>{{l.detail}}</small></div><div class="spacer"></div><span>{{l.duration}} ms</span>
        </div></article>
      </section>
    </div>
  </main>
</div>
</template>
