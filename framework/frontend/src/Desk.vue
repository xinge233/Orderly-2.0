<script setup lang="ts">
import { ref, onMounted, onBeforeUnmount, onActivated } from 'vue'
import type { Feature } from '../../contracts/internal/desktop'
import type { ResourceContext } from '../../contracts/public/resource'
import { manage, preview } from './api/bridge'
import {sample} from './appearance/preview'
import {controllers} from './appearance/manager'
import {dirty, assistantDraft, reveal} from './appearance/slots'
import {desktop} from './system'
import type {LocalCommands} from '../../contracts/public/local'
import ViewHost from './appearance/ViewHost.vue'

interface Change {id:string;state:string;at:string;caller:string;tool:string;detail:string;inverseOf?:string}
interface Access {enabled:boolean;model:boolean;automatic:boolean}
interface Tool {name:string;source:string;risk:number;description:string;access:Access}
interface State {
  root:string|null; configured:boolean; model:string; history:Change[]; tools:Tool[]
  backends?:{id:string;version:string;publisher:string;sha256:string;builtin:boolean;warning?:string}[]
  packages:{id:string;kind:string;version:string;publisher:string;hash:string;generation?:string;text?:string}[]
}
const emit=defineEmits<{navigate:[page:string]}>()
const {feature,page}=defineProps<{feature?:Feature;page:string}>()
const state=ref<State>(), context=ref<ResourceContext>(), busy=ref(false), error=ref(''), prompt=assistantDraft, reply=ref('')
const resourceView=ref<InstanceType<typeof ViewHost>>()
const running=ref(false)
const pending=ref(0), notice=ref(''), filter=ref('')
const labels:Record<string,string>={pending:'待确认',cancelled:'已取消',expired:'已过期',done:'已完成',
  conflict:'对象冲突',undone:'已撤销',rolledBack:'已补偿',uncertain:'待核对',executing:'执行中'}
let closed=false,revision=dirty.value
function request<T>(action:string,fields:Record<string,unknown>={}){
  if(preview)return sample<T>(action,fields)
  return manage<T>('desk',{action,...fields},id=>pending.value=id)
}
async function localCommand(){
  if(busy.value||!prompt.value.trim())return
  busy.value=true;error.value='';reply.value=''
  try{
    const url=new URL('./extensions/assistant/view.js',document.baseURI).href
    const {run}=await import(/* @vite-ignore */url) as {run:LocalCommands}
    const result=await run(prompt.value,(source,operation,args)=>request('rule',{source,operation,args}))
    reply.value=result.text
    await refresh()
    if(result.page)emit('navigate',result.page)
  }catch(e){error.value=(e as Error).message}
  finally{busy.value=false;pending.value=0}
}
async function refresh(){state.value=await request<State>('state')}
async function perform(action:string,fields:Record<string,unknown>={}){
  if(busy.value) return
  busy.value=true;error.value='';notice.value=''
  try {
    const data=await request<Change & {text?:string;result?:unknown;isError?:boolean}>(action,fields)
    if(action==='replaceBackend'||action==='resetBackend'){
      notice.value='后端已更新，草稿已保留。旧预览已失效，请重新生成并检查工具权限。'
    }
    if(action==='ask'){
      if(data.isError) throw new Error('模型调用未通过本地校验，请检查参数和权限。')
      reply.value=data.text ?? JSON.stringify(data.result,null,2)
    }
    if(action==='undo') await request('confirm',{change:data.id})
    if(action==='recover' && data.state==='uncertain') error.value='仍有冲突，请检查原目录授权与文件状态。'
    await refresh()
    if(['undo','confirm','recover','root','clearRoot','access'].includes(action)) dirty.value++
    if(action==='root'&&feature)mount()
  } catch(e){error.value=(e as Error).message;await refresh().catch(()=>{})}
  finally{pending.value=0;busy.value=false}
}
function toggle(t:Tool, key:keyof Access){
  return perform('access',{tool:t.name,access:{...t.access,[key]:!t.access[key]}})
}
async function call<T>(operation:string,args:Record<string,unknown>={}):Promise<T>{
  if(closed || !feature) throw new Error('视图已关闭。')
  running.value=true
  try { return await invoke<T>(operation,args) }
  finally { running.value=false;pending.value=0 }
}
async function invoke<T>(operation:string,args:Record<string,unknown>):Promise<T>{
  notice.value=''
  const result=await request<T & Partial<Change>>('call',{source:feature!.id,operation,args})
  if(result?.state==='pending' && !closed){
    if(preview) throw Error('预览只读')
    const done=await request<Change>('confirm',{change:result.id})
    if(done.state!=='done') throw new Error('已取消，未写入。')
    reveal(feature!.id)
    notice.value='已保存，可在「操作与恢复」中撤销。'
    return done as T
  }
  if(result?.state==='done') notice.value='已保存。'
  return result
}
function mount(){
  if(!feature||closed||!state.value)return
  context.value=Object.freeze({call,root:state.value.root,chooseRoot:()=>perform('root')})
}
async function sync(){
  try{
    await refresh()
    if(feature && (!context.value||feature.kind==='filesystem'&&context.value.root!==state.value!.root))mount()
    else if(feature)await resourceView.value?.refresh()
  }catch(e){error.value=(e as Error).message}
}
function externalRefresh(){
  if(!busy.value&&!running.value&&(page==='changes'||page==='assistant'||feature?.kind==='interval'))void sync()
}
onMounted(()=>{window.addEventListener('external-write',externalRefresh);void sync()})
onActivated(()=>{
  if(revision!==dirty.value || page==='assistant'&&state.value){revision=dirty.value;void sync()}
})
onBeforeUnmount(()=>{window.removeEventListener('external-write',externalRefresh);closed=true;if(running.value&&pending.value) void manage('cancel',{requestId:pending.value}).catch(()=>{})})
</script>
<template>
<section class="desk" :aria-busy="busy">
  <div v-if="error" role="alert">{{error}}</div>
  <p v-if="notice" class="status">{{notice}}</p>
  <div v-if="feature&&running" class="row"><span class="quiet">正在处理…</span><button class="link" @click="manage('cancel',{requestId:pending})">请求停止</button></div>
  <template v-if="feature">
    <p v-if="!controllers[feature.id]" role="alert">模块前端不可用，请检查安装与兼容性。</p>
    <ViewHost ref="resourceView" v-else-if="context" :id="feature.id" :context="context" :key="feature.kind==='filesystem'?context.root??'':feature.id"/>
  </template>
  <template v-else-if="state">
    <template v-if="page==='assistant'">
      <h1>智能助手</h1>
      <p>在本机查安排、搜索文件，或生成新建安排的预览。输入“帮助”查看支持的说法。</p>
      <article>
        <textarea id="prompt" v-model="prompt" rows="5" maxlength="4000" placeholder="描述一次操作，例如查找明天的安排"></textarea>
        <div class="row">
          <button class="primary" id="local-command" :disabled="busy||!prompt.trim()" @click="localCommand">本机处理</button>
          <button class="link" @click="prompt='今天有什么安排'">今天有什么安排</button>
          <button class="link" @click="prompt='搜索文件 预算'">搜索文件 预算</button>
          <button class="link" @click="prompt='新建安排 明天上午9点到10点 项目评审'">新建安排</button>
        </div>
        <p v-if="desktop?.offline" id="offline-status">离线模式 · 云端请求已停用</p>
        <template v-else>
        <p>DeepSeek · {{state.model}} · {{state.configured?'仅发送本次输入、时间和已授权的工具定义':'请设置 DEEPSEEK_API_KEY 后重新启动'}}</p>
        <div class="row"><small>已开放 {{state.tools.filter(t=>t.access.model&&t.access.enabled).length}} 个工具 · 在权限设置中管理</small><div class="spacer"></div>
          <button class="border" v-if="busy" @click="manage('cancel',{requestId:pending})">停止</button>
          <button id="cloud-command" class="border" :disabled="busy||!prompt.trim()||!state.configured" @click="reply='';perform('ask',{prompt})">审核并发送至云端</button>
        </div>
        </template>
      </article>
      <article v-if="reply" id="assistant-answer"><h2>本次响应</h2><pre>{{reply}}</pre></article>
    </template>
    <template v-if="page==='access'">
      <h1>权限设置</h1><p>默认关闭模型调用。仅 R1 新增支持界面免确认，撤销与模型写入始终需要确认。</p>
      <article class="row"><b>{{state.root || '尚未授权目录'}}</b><div class="spacer"></div>
        <button class="border" @click="perform('root')">选择目录</button>
        <button v-if="state.root" class="link" @click="perform('clearRoot')">撤销目录授权</button></article>
      <article><div v-for="t in state.tools" :key="t.name" class="row line policy">
        <span class="tag">R{{t.risk}}</span><div>{{t.name}}<small>{{t.description}}</small></div><div class="spacer"></div>
        <label v-for="k in (['enabled','model','automatic'] as const)" :key="k" v-show="k!=='automatic'||t.risk===1">
          <input type="checkbox" :checked="t.access[k]" :disabled="busy" @click.prevent="toggle(t,k)">{{({enabled:'启用',model:'模型',automatic:'免确认'})[k]}}</label>
      </div></article>
    </template>
    <template v-if="page==='packages'">
      <div class="row"><h1>扩展安装</h1><div class="spacer"></div><button id="installer" class="primary" @click="perform('install')">从本机安装</button></div>
      <p>选择 .orderly 包。仅信任的原生模块可使用当前用户权限，重启后需手动启用。</p>
      <article v-for="b in state.backends" :key="b.id" style="overflow-wrap:anywhere">
        <div class="row"><b>{{b.id}} · {{b.version}}</b><span class="tag">{{b.builtin?'随附后端':'本机后端'}}</span>
          <div class="spacer"></div>
          <button class="border" :disabled="busy" @click="perform('replaceBackend',{source:b.id})">导入可信后端</button>
          <button v-if="!b.builtin" class="link" :disabled="busy" @click="perform('resetBackend',{source:b.id})">恢复随附版本</button>
        </div>
        <p>{{b.publisher}} · SHA-256 {{b.sha256}}</p><p v-if="b.warning">{{b.warning}}</p>
      </article>
      <div class="empty" v-if="!state.packages.length">暂无第三方扩展</div>
      <article v-for="p in state.packages" :key="p.id">
        <div class="row"><b>{{p.id}} v{{p.version}}</b>{{p.publisher}} · {{p.kind==='card'?'纯文本':'本机程序'}}<div class="spacer"></div>
          <button class="border" @click="perform(p.generation?'stop':'enable',{source:p.id})">{{p.generation?'停用':'启用'}}</button>
          <button class="link" @click="perform('uninstall',{source:p.id})">卸载</button></div>
        <p v-if="p.generation">{{p.text||'已运行，可从工具目录调用。'}}</p><small>SHA-256 {{p.hash}}</small>
      </article>
    </template>
    <template v-if="['assistant','changes'].includes(page)">
      <div class="row"><h2>{{page==='changes'?'操作与恢复':'待确认操作'}}</h2><div class="spacer"></div>
        <select v-if="page==='changes'" v-model="filter"><option value="">全部状态</option>
          <option v-for="(label,k) in labels" :key="k" :value="k">{{label}}</option></select>
        <button class="border" @click="perform('state')">刷新</button></div>
      <p>预览有效期五分钟。提交前重新核对对象，后续修改会阻止撤销。未核对的操作将暂停新的写入。</p>
      <div v-if="!state.history.length" id="no-changes" class="empty">还没有写入记录</div>
      <article v-for="c in state.history.filter(c=>page==='assistant'?c.state==='pending':!filter||c.state===filter)" :key="c.id">
        <div class="row"><b>{{c.tool}}</b><span class="tag">{{labels[c.state]}}</span><div class="spacer"></div>
          <small>{{c.caller}} · {{new Date(c.at).toLocaleString()}}</small></div>
        <pre>{{c.detail}}</pre>
        <div class="row"><small>{{c.id}}</small><div class="spacer"></div>
          <span v-if="c.state==='pending'&&c.caller==='本机桥接'">等待本机配对窗口确认</span>
          <template v-else-if="c.state==='pending'">
            <button class="border" data-discard @click="perform('discard',{change:c.id})">放弃</button>
            <button class="primary" @click="perform('confirm',{change:c.id})">核对并执行</button></template>
          <button v-if="c.state==='done'&&!c.inverseOf" class="border" @click="perform('undo',{change:c.id})">预览撤销</button>
          <button v-if="c.state==='uncertain'" class="primary" @click="perform('recover',{change:c.id})">重新核对与补偿</button>
        </div>
      </article>
    </template>
  </template>
</section>
</template>
