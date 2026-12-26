<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref, watch } from 'vue'
import { ArrowRight, Cable, ChevronRight, CircleAlert, Plus, RefreshCw, Play, Wrench } from '@lucide/vue'
import { manage, preview } from './api/bridge'
import type { Dashboard, Management, Route } from '../../contracts/internal/desktop'

const props = defineProps<{ page: string; revision?: number }>()
const state = ref<Dashboard>({routes:[],modules:[],services:[],history:[],samples:{},sharing:null})
const busy = ref(false), error = ref(''), selected = ref(''), query = ref('')
const input = ref('{}'), result = ref(''), format = ref('direct'), pending = ref(0)
const adding = ref(false), kind = ref('stdio'), id = ref(''), target = ref(''), args = ref('[]')
const shown = computed(() => state.value.routes.filter(r =>
  [r.tool.name,r.source,r.tool.description].join(' ').toLowerCase().includes(query.value.toLowerCase())))
const active = computed(() => shown.value.find(t => t.alias===selected.value) ?? shown.value[0])
const key = (r:Route) => ({source:r.source, tool:r.tool.name, version:r.version})

function example(schema: any): unknown {
  if (schema.default !== undefined) return schema.default
  if (schema.enum) return schema.enum[0]
  if (schema.type==='object') return Object.fromEntries(Object.entries(schema.properties ?? {}).map(([k,v])=>[k,example(v)]))
  if (schema.type==='array') return []
  if (schema.type==='integer' || schema.type==='number') return schema.minimum ?? 0
  if (schema.type==='boolean') return false
  return ''
}

watch(() => [active.value?.alias, active.value?.version].join('/'), () => {
  result.value = ''
  const route = active.value
  const sample = route && state.value.samples[route.source+'/'+route.tool.name]
  input.value = JSON.stringify(sample ?? example(route?.tool.input ?? {type:'object'}), null, 2)
})
watch(() => props.revision, () => void refresh())
function fail(e:unknown) { error.value = e instanceof Error ? e.message : '操作未完成。' }

async function refresh(op:Management='dashboard', options:Record<string,unknown>={}) {
  if (busy.value || preview) return
  busy.value = true
  error.value = ''
  try {
    state.value = await manage<Dashboard>(op,options)
    if (op==='connect') { adding.value=false; id.value=''; target.value=''; args.value='[]' }
  } catch (e) { fail(e) }
  finally { busy.value = false }
}
function add() {
  try {
    const parameters:unknown = kind.value==='stdio' ? JSON.parse(args.value) : []
    if (!Array.isArray(parameters) || parameters.some(v=>typeof v!=='string')) throw new Error('启动参数应为字符串数组。')
    void refresh('connect',{config:{id:id.value.trim(),kind:kind.value,target:target.value.trim(),arguments:parameters}})
  } catch (e) { fail(e) }
}
async function run(route:Route) {
  if (busy.value) return
  busy.value=true; error.value=''; result.value=''
  try {
    const args = JSON.parse(input.value)
    if (!args || typeof args!=='object' || Array.isArray(args)) throw new Error('请输入 JSON 对象。')
    const response = await manage<unknown>(format.value==='direct'?'invoke':'simulate',
      {...key(route),args,format:format.value},requestId=>{ pending.value=requestId })
    result.value = JSON.stringify(response,null,2)
  } catch(e) { fail(e) }
  finally {
    pending.value=0
    if (!route.builtin) {
      try { state.value = await manage<Dashboard>('dashboard') } catch (e) { fail(e) }
    }
    busy.value=false
  }
}
async function cancel(){
  if (pending.value) await manage('cancel',{requestId:pending.value}).catch(fail)
}
onMounted(()=>void refresh())
onUnmounted(()=>void cancel())
</script>

<template>
<section class="panel management" :aria-busy="busy">
  <div v-if="error" role="alert"><CircleAlert :size="16"/>{{error}}</div>
  <div v-if="page!=='modules'" class="row">
    <h1>{{ page==='services'?'MCP 服务':page==='tools'?'工具目录':'运行记录' }}</h1>
    <div class="spacer"></div>
    <button class="icon" title="刷新列表" :disabled="busy" @click="refresh()"><RefreshCw :size="17"/></button>
    <button v-if="page==='services'" id="add-service" class="primary" :disabled="busy||preview" @click="adding=!adding"><Plus :size="16"/>添加服务</button>
  </div>

  <template v-if="page==='modules'">
    <article v-for="item in state.modules" :key="item.id" :data-source="item.id">
      <div class="row"><span class="badge"><Wrench :size="19"/></span><h2>{{item.title}}</h2>
        <span class="tag">纯工具</span><div class="spacer"></div>
        <span class="status" :class="{off:!item.current}">{{item.current?'已加载 · v'+item.current.edition:'未加载'}}</span>
      </div>
      <p>{{item.description}}</p>
      <button v-if="!item.current" class="primary extra-load" :disabled="busy" @click="refresh('module',{source:item.id,version:item.editions[0]})">加载模块</button>
      <button v-else class="border extra-unload" :disabled="busy" @click="refresh('module',{source:item.id,version:''})">卸载模块</button>
    </article>
  </template>

  <template v-if="page==='tools'">
    <p>从模块管理加载内置工具，或连接外部服务。当前共 {{state.routes.length}} 个工具。</p>
    <div v-if="state.routes.length" class="tool-grid">
      <div class="tool-list">
        <input v-model="query" :disabled="busy" placeholder="搜索名称、来源" aria-label="搜索工具">
        <button v-for="r in shown" :key="r.alias" :disabled="busy" :data-tool="r.tool.name"
          :class="{chosen:r.alias===active?.alias}" @click="selected=r.alias; error=''">
          <span>{{r.tool.name}}<small>{{r.source}} · {{r.allowed?'已授权':'受限'}}</small></span><ChevronRight :size="15"/>
        </button>
      </div>
      <article v-if="active">
        <div class="row"><h2>{{active.tool.name}}</h2><span class="tag">{{active.builtin?'内置':active.source.startsWith('pkg.')?'已安装':'外部'}}</span></div>
        <p>{{active.tool.description}}</p>
        <details><summary>工具契约与模型别名</summary>
          <pre>{{JSON.stringify({alias:active.alias,input:active.tool.input,output:active.tool.output},null,2)}}</pre>
        </details>
        <p v-if="!active.tool.readOnly">该工具未声明只读，本阶段禁止调用。</p>
        <div class="row actions">
          <button v-if="!active.builtin && !active.source.startsWith('pkg.') && active.tool.readOnly" :disabled="busy" class="border" @click="refresh('grant',{...key(active),enable:!active.allowed})">{{active.allowed?'撤销授权':'审核并授权'}}</button>
          <button v-if="active.builtin" class="link" :disabled="busy" @click="refresh('export',key(active))">配对外部客户端 <ArrowRight :size="15"/></button>
        </div>
        <template v-if="active.allowed">
          <label for="arguments">调用参数 · JSON</label>
          <textarea id="arguments" v-model="input" rows="5" spellcheck="false" :disabled="busy"></textarea>
          <div class="row actions">
            <select v-model="format" :disabled="busy" aria-label="测试入口">
              <option value="direct">直接调用</option><option value="function">模拟函数调用</option><option value="text">模拟结构化文本</option>
            </select>
            <div class="spacer"></div>
            <button v-if="pending" class="border" @click="cancel">取消</button>
            <button v-else class="primary" id="run-tool" :disabled="busy" @click="run(active)"><Play :size="14"/>运行</button>
          </div>
          <small v-if="format!=='direct'">模拟模型输出，实际执行工具，不连接云端模型。</small>
          <pre v-if="result" id="tool-result">{{result}}</pre>
        </template>
      </article>
      <p v-else>未找到匹配的工具。</p>
    </div>
    <div v-else class="empty"><Wrench :size="28"/>暂无工具</div>
  </template>

  <template v-if="page==='services'">
    <p>服务与授权仅在本次运行有效。连接、重连与工具授权均需本机确认。</p>
    <article v-if="adding" id="connection-form">
      <form @submit.prevent="add">
        <label>传输方式<select v-model="kind" @change="target=''"><option value="stdio">本地 stdio</option><option value="http">Streamable HTTP</option></select></label>
        <label>来源标识<input required v-model="id" pattern="[a-z][a-z0-9\-]{0,30}" placeholder="如 local-notes"></label>
        <label>{{kind==='stdio'?'本机程序':'服务地址'}}<input required v-model="target" :placeholder="kind==='stdio'?'可信 .exe 的完整路径':'https://…/mcp'"></label>
        <label v-if="kind==='stdio'">启动参数<input v-model="args" placeholder="JSON 字符串数组"></label>
        <small>{{kind==='stdio'?'程序拥有当前用户权限。请勿在参数中填写密钥。':'仅 HTTPS 和本机回环 HTTP。HTTPS 令牌在原生窗口输入。'}}</small>
        <div class="row"><button class="primary" :disabled="busy">连接并发现工具</button><button type="button" class="border" @click="adding=false">关闭</button></div>
      </form>
    </article>
    <article v-for="service in state.services" :key="service.id">
      <div class="row"><Cable :size="18"/><h2>{{service.id}}</h2><span class="tag">{{service.kind}}</span>
        <div class="spacer"></div>{{service.changed?'声明已变更，请重连':service.connected?'已连接':'已停用'}}</div>
      <p>{{service.target}}</p>
      <div class="row">
        <button class="border" :disabled="busy" @click="refresh('reconnect',{source:service.id})">重新连接</button>
        <button v-if="service.connected" class="border" :disabled="busy" @click="refresh('disable',{source:service.id})">停用</button>
        <button class="link" :disabled="busy" @click="refresh('remove',{source:service.id})">移除</button>
      </div>
    </article>
    <div v-if="!state.services.length&&!adding" class="empty"><Cable :size="30"/>尚未连接外部服务</div>
    <article>
      <h2>本机 MCP 共享</h2>
      <p v-if="!state.sharing">默认关闭。在工具目录中配对内置只读工具。写入试点在系统设置中单独配对。</p>
      <template v-else><p>{{state.sharing.source}} / {{state.sharing.name}} · {{state.sharing.state}}</p>
        <button class="border" :disabled="busy" @click="refresh('revoke')">撤销连接</button>
      </template>
    </article>
  </template>

  <template v-if="page==='history'">
    <p>最近 100 次工具调用，仅保留参数字段名，关闭后清空。</p>
    <article class="audit">
      <div class="row" v-for="(l,i) in state.history" :key="i">
        <small>{{new Date(l.time).toLocaleTimeString()}}</small>
        <div><b>{{l.source}} / {{l.tool}}</b><small>{{l.caller}} · {{l.fields.join('、')}}</small></div>
        <div class="spacer"></div><span>{{l.status}}</span><small>{{l.duration}} ms</small>
      </div>
      <small v-if="!state.history.length">暂无调用记录</small>
    </article>
  </template>
</section>
</template>
