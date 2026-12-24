<script setup lang="ts">
import { toRefs } from 'vue'
import { ChevronLeft, ChevronRight, CalendarCheck, ListFilter, MapPin, Clock3, Cable, ArrowRight } from '@lucide/vue'
import type { CalendarBindings } from '../../contracts/view'

const props = defineProps<{ state: CalendarBindings }>()
const { busy, error, edition, preview, manage, chosen, weekNames, today, isToday, select,
  key, plus, week, month, cells, shiftMonth, visible, filter, expanded, category } = toRefs(props.state)
</script>

<template>
  <div v-if="error" role="alert">{{error}}</div>
  <div :aria-busy="busy" class="dashboard">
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
        <CalendarCheck :size="32"/>{{busy?'正在读取日程…':'没有符合条件的日程'}}
      </div>
      <button v-for="e in visible" :key="e.id" class="entry" :class="category(e.category)" :aria-expanded="expanded===e.id" @click="expanded=expanded===e.id?'':e.id">
        <span class="time">{{e.start}}<small>{{e.end}}</small></span>
        <span class="stripe"></span>
        <span class="subject">{{e.title}}<small><MapPin :size="13"/>{{e.place}}</small></span>
        <span class="tag">{{e.category}}</span><ChevronRight :size="16" class="chev"/>
        <span v-if="expanded===e.id" class="extra"><Clock3 :size="14"/>{{key(chosen)}}　{{e.start}} – {{e.end}}　·　日程 v{{edition}}</span>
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
        <div class="row"><span class="badge"><Cable :size="19"/></span><h3>日程服务</h3><div class="spacer"></div><span class="status">{{preview?'模拟':'已连接'}}</span></div>
        <dl><dt>模块版本</dt><dd>{{'v'+edition}}</dd><dt>调用方式</dt><dd>{{preview?'Mock':'MCP · stdio'}}</dd></dl>
        <button class="link" @click="manage">管理模块<ArrowRight :size="15"/></button>
      </article>
    </section>
  </div>
</template>

<style scoped src="./styles.css"></style>
