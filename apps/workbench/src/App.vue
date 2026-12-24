<script setup lang="ts">
import { ref, computed, onMounted, nextTick } from 'vue'
import { CalendarDays, Blocks, History, ChevronRight, ChevronLeft, RefreshCw, ArrowRight,
  MapPin, Cable, Monitor, CalendarCheck, RotateCw, ArrowLeftRight, Power, ShieldAlert,
  X, Check, Clock3, CircleAlert, ArrowUpRight, ListFilter } from '@lucide/vue'
import { send, ready, preview, type Operation, type Module, type Entry } from './bridge'

const nav = [
  {id:'agenda',name:'我的日程',icon:CalendarDays},
  {id:'modules',name:'模块管理',icon:Blocks},
  {id:'history',name:'运行记录',icon:History}
]
const page=ref('agenda')
const current=ref<Module|null>(null), entries=ref<Entry[]>([])
const busy=ref(false), error=ref(''), lastDuration=ref(0)
const log=ref<{time:string;action:string;detail:string;duration:number;failed:boolean}[]>([])
const today = () => new Date()
const chosen=ref(today()), filter=ref('全部'), expanded=ref('')
const weekNames=['一','二','三','四','五','六','日']
function plus(day:Date,n:number){return new Date(day.getFullYear(),day.getMonth(),day.getDate()+n,12)}
function key(day:Date){ return [day.getFullYear(),String(day.getMonth()+1).padStart(2,'0'),String(day.getDate()).padStart(2,'0')].join('-') }
const isToday=computed(()=>key(chosen.value)===key(today()))
const week=computed(()=>weekNames.map((w,i)=>({w,date:plus(chosen.value,i-(chosen.value.getDay()+6)%7)})))
const month=ref(new Date(chosen.value.getFullYear(),chosen.value.getMonth(),1))
const cells=computed(()=>{
  const first=month.value, offset=(first.getDay()+6)%7
  const days=new Date(first.getFullYear(),first.getMonth()+1,0).getDate()
  return Array.from({length:Math.ceil((days+offset)/7)*7},(_,i)=>plus(first,i-offset))
})
function shiftMonth(n:number){ month.value=new Date(month.value.getFullYear(),month.value.getMonth()+n,1) }
function select(date:Date){
  if(busy.value)return
  chosen.value=date
  month.value=new Date(date.getFullYear(),date.getMonth(),1)
  expanded.value=''
  entries.value=[]
  if(current.value) void invoke('read')
}
const visible=computed(()=>entries.value.filter(e=>filter.value==='全部'||filter.value===e.category))
const category=(c:string)=>c==='专注'?'focus':c==='会议'?'meeting':'life'
const descriptions:Record<Operation,string>={start:'加载日程',read:'查询日程',v1:'切换至 1.0',v2:'切换至 2.0',unload:'卸载模块',fault:'检查不兼容版本'}
const target=computed(()=>current.value?.edition==='1.0'?'2.0':'1.0')
async function invoke(op:Operation){
  if(busy.value)return
  busy.value=true
  error.value=''
  const start=performance.now(), date=key(chosen.value)
  let detail=''
  try{
    const reply=await send(op,date)
    current.value=reply.current
    if(reply.error)throw new Error(reply.error)
    if(reply.data && (reply.data.module.generation!==current.value?.generation||reply.data.agenda.date!==date))
      throw new Error('日程响应已经过期，请刷新。')
    entries.value=reply.data?.agenda.items??[]
    detail=current.value?'v'+current.value.edition+' · '+date+' · '+entries.value.length+' 项日程':'进程已释放'
    if(op!=='read')filter.value='全部'
  }catch(e){
    error.value=e instanceof Error?e.message:'操作失败'
    detail=error.value
  }finally{
    lastDuration.value=Math.round(performance.now()-start)
    log.value.unshift({time:today().toLocaleTimeString('zh-CN',{hour12:false}),action:descriptions[op],detail,duration:lastDuration.value,failed:!!error.value})
    log.value.length=Math.min(100,log.value.length)
    busy.value=false
  }
  if(op==='start'&&!error.value){await nextTick();requestAnimationFrame(()=>ready(date))}
}
onMounted(()=>invoke('start'))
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
    <div class="bottom"><Monitor :size="17"/><div>{{preview?'浏览器预览':'本地工作台'}}<small>{{preview?'模拟数据':'Windows · P0'}}</small></div></div>
  </aside>

  <main>
    <header>
      <span>工作空间</span><ChevronRight :size="14"/><strong>{{nav.find(n=>n.id===page)?.name}}</strong>
      <div class="spacer"></div>
      <span class="sample">{{preview?'模拟预览':'示例数据'}}</span>
      <button class="icon refresh" title="刷新日程" :disabled="busy||!current" @click="invoke('read')"><RefreshCw :class="{spin:busy}" :size="16"/></button>
    </header>
    <div class="scroll" :key="page">
      <div v-if="error" role="alert"><CircleAlert :size="17"/>{{error}}<button class="icon" aria-label="关闭提示" @click="error=''"><X :size="16"/></button></div>
      <div v-if="page==='agenda'" class="dashboard">
        <section>
          <div class="heading">
            <h1>{{chosen.getMonth()+1}}月{{chosen.getDate()}}日</h1>
            <span>星期{{weekNames[(chosen.getDay()+6)%7]}}</span>
            <div class="spacer"></div>
            <button class="border" id="today" :disabled="isToday||busy" @click="select(today())">今天</button>
            <button class="icon" title="前一天" :disabled="busy" @click="select(plus(chosen,-1))"><ChevronLeft :size="18"/></button>
            <button class="icon" id="next-day" title="后一天" :disabled="busy" @click="select(plus(chosen,1))"><ChevronRight :size="18"/></button>
          </div>
          <div class="week"><button v-for="d in week" :key="key(d.date)" :disabled="busy" :class="{picked:key(d.date)===key(chosen)}" @click="select(d.date)">
            <small>周{{d.w}}</small>{{d.date.getDate()}}
          </button></div>
          <div class="row list-head"><h2>日程安排</h2><span class="count">{{visible.length}}</span><div class="spacer"></div>
            <label><ListFilter :size="15"/><select aria-label="筛选日程" v-model="filter"><option v-for="c in ['全部','专注','会议','生活']" :key="c">{{c}}</option></select></label>
          </div>
          <div v-if="!visible.length" class="empty">
            <CalendarCheck :size="32"/>{{busy?'正在读取日程…':current?'没有符合条件的日程':'日程模块尚未加载'}}
            <button v-if="!busy&&!current" class="primary" @click="invoke('v1')">加载日程模块</button>
          </div>
          <button v-for="e in visible" :key="e.id" class="entry" :class="category(e.category)" :aria-expanded="expanded===e.id" @click="expanded=expanded===e.id?'':e.id">
            <span class="time">{{e.start}}<small>{{e.end}}</small></span>
            <span class="stripe"></span>
            <span class="subject">{{e.title}}<small><MapPin :size="13"/>{{e.place}}</small></span>
            <span class="tag">{{e.category}}</span><ChevronRight :size="16" class="chev"/>
            <span v-if="expanded===e.id" class="extra"><Clock3 :size="14"/>{{key(chosen)}}　{{e.start}} – {{e.end}}　·　日程 v{{current?.edition}}</span>
          </button>
        </section>
        <section class="rail">
          <article class="month">
            <div class="row"><h3>{{month.getFullYear()}}年{{month.getMonth()+1}}月</h3><div class="spacer"></div>
              <button class="icon" title="上个月" @click="shiftMonth(-1)"><ChevronLeft :size="16"/></button>
              <button class="icon" title="下个月" @click="shiftMonth(1)"><ChevronRight :size="16"/></button>
            </div>
            <div class="grid"><small v-for="w in weekNames" :key="w">{{w}}</small>
              <button v-for="d in cells" :key="key(d)" :title="key(d)" :disabled="busy" :class="{picked:key(d)===key(chosen),other:d.getMonth()!==month.getMonth(),now:key(d)===key(today())}" @click="select(d)">{{d.getDate()}}</button>
            </div>
          </article>
          <article class="connection">
            <div class="row"><span class="badge"><Cable :size="19"/></span><h3>日程服务</h3><div class="spacer"></div><span class="status" :class="{off:!current}">{{preview?'模拟':current?'已连接':'离线'}}</span></div>
            <dl><dt>模块版本</dt><dd>{{current?'v'+current.edition:'未加载'}}</dd><dt>调用方式</dt><dd>{{preview?'Mock':'MCP · stdio'}}</dd></dl>
            <button class="link" @click="page='modules'">管理模块<ArrowRight :size="15"/></button>
          </article>
        </section>
      </div>
      <section v-else-if="page==='modules'" class="panel" :data-edition="current?.edition">
        <h1>模块管理</h1><p>切换日程服务版本，工作台和所选日期保持不变。</p>
        <article>
          <div class="row"><span class="badge"><CalendarDays :size="20"/></span><h2>日程</h2><span class="tag">只读</span><div class="spacer"></div><span class="status" :class="{off:!current}">{{busy?'处理中':current?'已加载':'已卸载'}}</span></div>
          <dl><dt>当前版本</dt><dd>{{current?'v'+current.edition:'—'}}</dd><dt>工具</dt><dd>calendar_agenda</dd><dt>进程 ID</dt><dd>{{current?.pid||'—'}}</dd><dt>加载代次</dt><dd>{{current?.generation??'—'}}</dd><dt>上次操作耗时</dt><dd>{{lastDuration}} ms</dd></dl>
          <p>v1.0 提供四项示例日程，v2.0 增加「晚间复盘」。</p>
          <div class="row" v-if="current">
            <button class="primary" id="switch" :disabled="busy" @click="invoke(target==='2.0'?'v2':'v1')"><ArrowLeftRight :size="16"/>切换至 v{{target}}</button>
            <button class="border" id="unload" :disabled="busy" @click="invoke('unload')"><Power :size="16"/>卸载</button>
            <button class="link" @click="page='agenda'">查看日程<ArrowUpRight :size="16"/></button>
          </div>
          <button v-else id="load" class="primary" :disabled="busy" @click="invoke('v1')"><RotateCw :size="16"/>加载 v1.0</button>
        </article>
        <article><h3><ShieldAlert :size="18"/>失败恢复测试</h3>
          <p>尝试加载一份缺少日程工具的候选包。预检应拒绝它，并保留当前版本。</p>
          <button class="border" id="fault" :disabled="busy||!current" @click="invoke('fault')">测试不兼容版本</button>
        </article>
      </section>
      <section v-else class="panel">
        <h1>运行记录</h1><p>本次启动的最近 100 条操作，关闭后清空。</p>
        <article class="logs"><div class="row" v-for="(l,i) in log" :key="i">
          <CircleAlert v-if="l.failed" :size="16" color="#b54b34"/><Check v-else :size="16" color="#19866a"/>
          <span>{{l.time}}</span><div><b>{{l.action}}</b><small>{{l.detail}}</small></div><div class="spacer"></div><span>{{l.duration}} ms</span>
        </div></article>
      </section>
    </div>
  </main>
</div>
</template>
