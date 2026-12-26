<script setup lang="ts">
import type { ScheduleBindings } from '../../contracts/schedule'
const { model }=defineProps<{model:ScheduleBindings}>()
const { day, query, category, busy, error, rows, selected, editing, form, conflicts, fmt, edit, load, step, today }=model
</script>
<template>
<div class="schedule" :aria-busy="busy">
  <div class="row"><h1>我的日程</h1><span class="tag">{{rows.length}} 项</span><div class="spacer"></div>
    <button id="new-event" class="primary" :disabled="busy" @click="edit()">＋ 新建日程</button></div>
  <p>本地时间 · 只保存在这台电脑上</p>
  <form class="row filters" @submit.prevent="load()">
    <button class="border" type="button" aria-label="前一天" @click="step(-1)">‹</button>
    <input aria-label="日期" type="date" v-model="day" @change="load()"/>
    <button class="border" type="button" aria-label="后一天" @click="step(1)">›</button>
    <button class="link" type="button" @click="day=today;load()">今天</button>
    <button class="link" type="button" @click="day='';load()">全部</button>
    <input class="spacer" v-model="query" placeholder="搜索标题、地点或备注"/>
    <input class="category" v-model="category" placeholder="分类"/><button class="border">筛选</button>
  </form>
  <div role="alert" v-if="error">{{error}}</div>
  <div class="columns" :class="{editing}">
    <div>
      <div v-if="!rows.length" class="empty" id="empty-day">
        <strong>{{day?day.replaceAll('-',' / '):'全部日期'}}</strong>
        <span>{{query||category?'没有匹配结果':'还没有安排'}}</span>
        <button v-if="!editing" class="link" @click="edit()">添加一项安排 →</button>
      </div>
      <button class="event" v-for="r in rows" :key="r.key" @click="edit(r)">
        <time>{{fmt(r.data.start)}}<small>{{fmt(r.data.end)}}</small></time>
        <span><b>{{r.data.title}}</b><small>{{r.data.place}} {{r.data.notes}}</small></span>
        <span v-if="r.data.category" class="tag">{{r.data.category}}</span>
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
</div>
</template>
<style scoped>
.filters{margin-bottom:22px}.category{width:86px}
.columns.editing{display:grid;grid-template-columns:minmax(0,1fr) minmax(300px,40%);gap:18px}
.event{width:100%;display:grid;grid-template-columns:auto 1fr auto;text-align:left;gap:16px;padding:19px 16px;border:1px solid var(--line);border-left:4px solid var(--accent);margin-bottom:10px}
.event time{color:var(--accent);font-weight:600}
.event small{margin-top:5px;white-space:pre-wrap}
.editor{display:grid;gap:14px;padding:22px;border-radius:16px;background:var(--surface,#f6f7fb);align-content:start}
.editor label{justify-content:space-between}
.editor label input{width:80%}
.event{background:var(--surface);color:var(--ink)}.editor,.event{border-radius:var(--radius)}
@container (max-width:640px){.columns.editing{grid-template-columns:1fr}.editor{grid-row:1}}
</style>
