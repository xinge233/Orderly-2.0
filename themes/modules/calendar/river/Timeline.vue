<script setup lang="ts">
import type { ScheduleBindings } from '../../../../modules/calendar/contracts/schedule'
const { model }=defineProps<{model:ScheduleBindings}>()
const { day, query, category, busy, error, rows, selected, editing, form, conflicts, fmt, edit, load, step, today }=model
import { computed } from 'vue'
const days=computed(()=>{
  const d=new Date((day.value||today)+'T12:00')
  d.setDate(d.getDate()-(d.getDay()+6)%7)
  return [...'一二三四五六日'].map((label,i)=>{
    const t=new Date(d);t.setDate(d.getDate()+i)
    return { label, n:t.getDate(), value:new Date(+t-60000*t.getTimezoneOffset()).toISOString().slice(0,10) }
  })
})
</script>
<template>
<section class="river" :aria-busy="busy">
  <div class="row"><h1>{{day?day.slice(0,7).replace('-',' 年 ')+' 月':'全部安排'}}</h1><div class="spacer"></div>
    <button class="border" @click="step(-7)" aria-label="上周">‹</button>
    <button class="link" @click="day=today;load()">今天</button>
    <button class="border" @click="step(7)" aria-label="下周">›</button>
    <button :disabled="busy" id="new-event" class="primary" @click="edit()">＋ 新建日程</button>
  </div>
  <div class="orbit-week">
    <button v-for="d in days" :key="d.value" :aria-pressed="d.value===day" @click="day=d.value;load()">
      <span>周{{d.label}}</span><strong>{{d.n}}</strong><i v-if="d.value===today"></i></button>
  </div>
  <form class="row" @submit.prevent="load()">
    <input type="date" v-model="day" aria-label="日期" @change="load()">
    <input v-model="query" class="spacer" placeholder="搜索安排"/>
    <input v-model="category" style="width:90px" placeholder="分类"/>
    <button class="border">筛选</button><button type="button" class="link" @click="day='';load()">全部</button>
  </form>
  <div v-if="error" role="alert">{{error}}</div>
  <div class="current" :class="{editing}">
    <div class="stream">
      <div v-if="!rows.length" id="empty-day"><b>这段时间没有安排</b><p>选一个日期，开始规划。</p></div>
      <button v-for="r in rows" :key="r.key" @click="edit(r)" class="moment">
        <time>{{fmt(r.data.start)}} – {{fmt(r.data.end)}}</time>
        <strong>{{r.data.title}}</strong><small>{{r.data.place}} {{r.data.category}} {{r.data.notes}}</small>
      </button>
    </div>
    <form v-if="editing" class="editor" @submit.prevent="load(selected?'edit':'create')">
      <h2>{{selected?'编辑日程':'新建日程'}}</h2>
      <input id="event-title" v-model="form.title" required maxlength="240" placeholder="日程标题"/>
      <label>开始<input type="datetime-local" required v-model="form.start"/></label>
      <label>结束<input type="datetime-local" required v-model="form.end"/></label>
      <small v-if="conflicts.length">当前列表中有 {{conflicts.length}} 项重叠，确认时会核对全部安排。</small>
      <input v-model="form.place" placeholder="地点"/><input v-model="form.category" placeholder="分类"/>
      <textarea maxlength="1024" rows="3" placeholder="备注" v-model="form.notes"></textarea>
      <div class="row">
        <button type="button" v-if="selected" class="link" @click="load('delete')">删除</button>
        <div class="spacer"></div>
        <button type="button" id="close-form" class="border" @click="editing=false">取消</button>
        <button class="primary" :disabled="busy">预览保存</button>
      </div>
    </form>
  </div>
</section>
</template>
<style scoped>
.orbit-week{display:grid;grid-template-columns:repeat(7,1fr);gap:6px;padding:18px 0}
.orbit-week button{flex-direction:column;position:relative;background:var(--surface);border:1px solid var(--line);border-radius:var(--radius);padding:16px 0;gap:5px}
.orbit-week strong{font-size:22px;font-weight:500}
.orbit-week span{font-size:12px}
.orbit-week i{width:5px;height:5px;border-radius:50%;position:absolute;bottom:5px;background:currentColor}
.orbit-week [aria-pressed=true]{background:var(--accent);color:var(--on-accent)}
.current{display:grid;gap:24px;margin-top:22px}
.current.editing{grid-template-columns:minmax(0,1fr) minmax(300px,44%)}
.stream{margin-left:10px;border-left:1px solid var(--line);padding-left:24px}
.moment,#empty-day{position:relative;display:grid;text-align:left;justify-content:stretch;width:100%;padding:18px;margin-bottom:12px;border:1px solid var(--line);background:var(--surface);border-radius:var(--radius)}
.moment strong{font-size:18px}
time{color:var(--accent)}
.moment:before,#empty-day:before{content:'';width:9px;height:9px;border-radius:50%;background:var(--accent);box-shadow:0 0 0 5px var(--wash);position:absolute;left:-30px;top:22px}
.editor{display:grid;gap:12px;background:var(--surface);padding:18px;border-radius:var(--radius);align-content:start}
.editor label{justify-content:space-between}
@container (max-width:620px){.current.editing{grid-template-columns:1fr}.editor{grid-row:1}}
</style>
