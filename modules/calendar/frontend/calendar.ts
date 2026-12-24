import { ref, computed, reactive, shallowRef } from 'vue'
import type { ModuleContext } from '../../../framework/contracts/public/view'
import type { Entry, Agenda } from '../contracts/view'

export function createCalendar(initial: ModuleContext) {
  const context = shallowRef(initial)
  const busy = ref(false), entries = ref<Entry[]>([]), error = ref('')
  const edition = computed(() => context.value.edition)
  const preview = initial.preview
  const manage = initial.manage
  let serial = 0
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
    void refresh().catch(() => { /* error is rendered by the view */ })
  }
  const visible=computed(()=>entries.value.filter(e=>filter.value==='全部'||filter.value===e.category))
  const category=(c:string)=>c==='专注'?'focus':c==='会议'?'meeting':'life'

  async function refresh(next = context.value) {
    if (next !== context.value) {
      context.value = next
      filter.value = '全部'
      expanded.value = ''
      entries.value = []
    }
    const request = ++serial
    const date = key(chosen.value)
    busy.value = true
    error.value = ''
    try {
      const result = await next.call('calendar_agenda', {date}) as Agenda
      if (request !== serial) return
      if (result.date !== date || result.edition !== next.edition)
        throw new Error('日程响应已经过期，请刷新。')
      entries.value = result.items
    } catch (e) {
      if (request === serial) error.value = e instanceof Error ? e.message : '查询失败'
      throw e
    } finally {
      if (request === serial) busy.value = false
    }
  }

  const state = reactive({ busy, error, edition, preview, manage, chosen, weekNames, today, isToday,
    select, key, plus, week, month, cells, shiftMonth, visible, filter, expanded, category })
  return { state, refresh, cancel: () => { ++serial } }
}
