<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import type { ScheduleBindings } from '../../contracts/schedule'

const { model }=defineProps<{model:ScheduleBindings}>()
const { day, query, category, busy, error, rows, selected, editing, form, conflicts, fmt, edit, load, today }=model

const weekdays=['一','二','三','四','五','六','日']
const two=(n:number)=>String(n).padStart(2,'0')
const dateOf=(d:Date)=>`${d.getFullYear()}-${two(d.getMonth()+1)}-${two(d.getDate())}`
// The month view owns its calendar cursor; the shared model filters all dates
// while it is mounted so every day cell can show its events.
const cursor=ref((day.value||today).slice(0,7))
const picked=ref('')
let alive=true
onBeforeUnmount(()=>{alive=false})

const parts=computed(()=>{
  const [year,month]=cursor.value.split('-').map(Number)
  return {year,month}
})
const heading=computed(()=>`${parts.value.year} 年 ${parts.value.month} 月`)
const days=computed(()=>{
  const {year,month}=parts.value
  const first=new Date(year,month-1,1)
  const start=new Date(year,month-1,1-(first.getDay()+6)%7)
  return Array.from({length:42},(_,i)=>{
    const d=new Date(start.getFullYear(),start.getMonth(),start.getDate()+i)
    const value=dateOf(d)
    return {
      value,
      n:d.getDate(),
      inMonth:d.getMonth()===month-1,
      today:value===today,
      rest:[0,6].includes(d.getDay()),
      events:rows.value
        .filter(r=>typeof r.data.start==='string'&&r.data.start.slice(0,10)===value)
        .sort((a,b)=>a.data.start.localeCompare(b.data.start))
    }
  })
})
const monthCount=computed(()=>days.value.reduce((n,d)=>n+d.events.length,0))

function shiftMonth(delta:number){
  const {year,month}=parts.value
  const target=new Date(year,month-1+delta,1)
  cursor.value=`${target.getFullYear()}-${two(target.getMonth()+1)}`
  picked.value=''
}
function whenIdle(){
  return new Promise<void>(resolve=>{
    if(!busy.value){resolve();return}
    const stop=watch(busy,value=>{
      if(!value){stop();resolve()}
    },{flush:'sync'})
  })
}
async function refreshAll(){
  day.value=''
  await whenIdle()
  if(!alive||day.value!=='')return
  await load()
}
onMounted(()=>{void refreshAll()})
function showToday(){
  cursor.value=today.slice(0,7)
  picked.value=today
  void refreshAll()
}
function clearFilters(){
  query.value=''
  category.value=''
  void refreshAll()
}
function startNew(){
  day.value=picked.value||today
  edit()
}
function cancel(){
  if(busy.value)return
  editing.value=false
  day.value=''
}
async function save(op:'create'|'edit'|'delete'){
  await load(op)
  if(!alive||editing.value)return
  picked.value=''
  if(day.value!==''){
    day.value=''
    await load()
  }
}
</script>
<template>
<section class="month-board" :aria-busy="busy" data-month-view>
  <div class="row month-head">
    <h1>{{heading}}</h1><span class="tag">{{monthCount}} 项</span><div class="spacer"></div>
    <button type="button" class="border" :disabled="busy" aria-label="上个月" @click="shiftMonth(-1)">‹</button>
    <button type="button" class="link" :disabled="busy" @click="showToday">今天</button>
    <button type="button" class="border" :disabled="busy" aria-label="下个月" @click="shiftMonth(1)">›</button>
    <button type="button" id="new-event" class="primary" :disabled="busy" @click="startNew">＋ 新建日程</button>
  </div>
  <form class="row month-filters" @submit.prevent="refreshAll">
    <input v-model="query" class="spacer" placeholder="搜索标题、地点或备注" aria-label="搜索安排"/>
    <input v-model="category" class="month-category" placeholder="分类" aria-label="分类"/>
    <button class="border" :disabled="busy">筛选</button>
    <button type="button" class="link" :disabled="busy" @click="clearFilters">重置</button>
  </form>
  <p v-if="picked" class="month-picked">已选 {{picked}} · 可在右侧新建或点选当天安排</p>
  <div v-if="error" role="alert">{{error}}</div>
  <div class="month-workspace" :class="{editing}">
    <div class="month-scroll">
      <div class="month-weekdays" aria-hidden="true">
        <span v-for="(label,i) in weekdays" :key="label" :class="{rest:i>4}">周{{label}}</span>
      </div>
      <div class="month-grid" role="grid" aria-label="月历">
        <div v-for="d in days" :key="d.value" class="month-cell"
             :class="{outside:!d.inMonth,rest:d.rest,picked:d.value===picked,isToday:d.today}"
             :data-date="d.value" :data-outside="!d.inMonth" :data-today="d.today" role="gridcell">
          <button type="button" class="month-day" :aria-pressed="d.value===picked"
                  :aria-label="d.value" @click="picked=d.value">{{d.n}}<i v-if="d.today" aria-hidden="true"></i></button>
          <div class="month-events">
            <button v-for="r in d.events.slice(0,3)" :key="r.key" type="button" class="month-event"
                    :title="r.data.title+' · '+fmt(r.data.start)+' – '+fmt(r.data.end)"
                    @click="edit(r)">
              <time>{{r.data.start.slice(11)}}</time><span>{{r.data.title}}</span>
            </button>
            <small v-if="d.events.length>3" class="month-more">另有 {{d.events.length-3}} 项</small>
          </div>
        </div>
      </div>
    </div>
    <form v-if="editing" class="month-editor" @submit.prevent="save(selected?'edit':'create')">
      <h2>{{selected?'编辑日程':'新建日程'}}</h2>
      <input id="event-title" v-model="form.title" required maxlength="240" placeholder="日程标题"/>
      <label>开始<input type="datetime-local" required v-model="form.start"/></label>
      <label>结束<input type="datetime-local" required v-model="form.end"/></label>
      <small v-if="conflicts.length">当前列表中有 {{conflicts.length}} 项重叠，确认时会核对全部安排。</small>
      <input v-model="form.place" maxlength="120" placeholder="地点"/>
      <input v-model="form.category" maxlength="60" placeholder="分类"/>
      <textarea maxlength="1024" rows="3" placeholder="备注" v-model="form.notes"></textarea>
      <div class="row">
        <button type="button" v-if="selected" class="link" :disabled="busy" @click="save('delete')">删除</button>
        <div class="spacer"></div>
        <button type="button" id="close-form" class="border" :disabled="busy" @click="cancel">取消</button>
        <button class="primary" :disabled="busy">预览保存</button>
      </div>
    </form>
  </div>
</section>
</template>
<style scoped>
.month-head,.month-filters{margin-bottom:14px}
.month-category{width:96px}
.month-picked{margin:0 0 10px;font-size:13px;color:var(--accent)}
.month-workspace.editing{display:grid;grid-template-columns:minmax(0,1fr) minmax(300px,36%);gap:18px;align-items:start}
.month-scroll{overflow-x:auto;border:1px solid var(--line);border-radius:var(--radius);background:var(--surface)}
.month-weekdays,.month-grid{display:grid;grid-template-columns:repeat(7,minmax(92px,1fr));min-width:644px}
.month-weekdays span{padding:9px 4px;text-align:center;font-size:12px;letter-spacing:.08em;color:var(--muted,inherit);opacity:.72;border-bottom:1px solid var(--line)}
.month-weekdays .rest{color:var(--accent)}
.month-cell{min-height:98px;padding:6px 7px 8px;border-right:1px solid var(--line);border-bottom:1px solid var(--line);display:flex;flex-direction:column;gap:4px;min-width:0}
.month-cell:nth-child(7n){border-right:0}
.month-cell:nth-last-child(-n+7){border-bottom:0}
.month-cell.outside{opacity:.48}
.month-cell.rest{background:color-mix(in srgb,var(--wash) 38%,transparent)}
.month-cell.picked{background:var(--wash);box-shadow:inset 0 0 0 2px var(--accent)}
.month-day{position:relative;align-self:flex-start;display:inline-flex;align-items:center;justify-content:center;width:26px;height:26px;padding:0;border:0;border-radius:50%;background:transparent;color:var(--ink);font-size:13px;font-variant-numeric:tabular-nums}
.month-day:hover{background:var(--surface);box-shadow:0 0 0 1px var(--line)}
.month-day i{position:absolute;bottom:1px;left:50%;width:4px;height:4px;margin-left:-2px;border-radius:50%;background:var(--accent)}
.month-cell.isToday .month-day{background:var(--accent);color:var(--on-accent);font-weight:700}
.month-cell.isToday .month-day i{display:none}
.month-events{display:grid;gap:3px;min-width:0}
.month-event{display:flex;align-items:baseline;gap:5px;width:100%;padding:3px 5px;border:0;border-left:3px solid var(--accent);border-radius:2px;background:var(--wash);color:var(--ink);font-size:12px;text-align:left;overflow:hidden}
.month-event:hover{outline:1px solid var(--accent)}
.month-event time{flex:none;font-size:10px;color:var(--accent);font-variant-numeric:tabular-nums}
.month-event span{overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.month-more{padding-left:7px;font-size:11px;opacity:.7}
.month-editor{display:grid;gap:12px;padding:18px;border:1px solid var(--line);border-radius:var(--radius);background:var(--surface);align-content:start}
.month-editor h2{margin:0 0 2px;font-size:18px}
.month-editor label{justify-content:space-between}
.month-editor label input{width:78%}
@container (max-width:900px){.month-workspace.editing{grid-template-columns:1fr}.month-editor{grid-row:1}}
</style>
