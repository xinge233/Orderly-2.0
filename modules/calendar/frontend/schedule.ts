import { onMounted, ref, computed } from 'vue'
import type { ResourceContext } from '../../../framework/contracts/public/resource'
import type { EventData, Item, ScheduleBindings } from '../contracts/schedule'
import viewCatalog from '../themes/views.json'

export function bindings(context:ResourceContext):ScheduleBindings {
  const dateString=(d:Date)=>new Date(d.getTime()-60000*d.getTimezoneOffset()).toISOString().slice(0,10)
  const today=dateString(new Date())
  const day=ref(today), query=ref(''), category=ref(''), busy=ref(false), error=ref('')
  const rows=ref<Item[]>([]), selected=ref<Item>(), editing=ref(false)
  const empty=():EventData=>({title:'',start:(day.value||today)+'T09:00',end:(day.value||today)+'T10:00',place:'',category:'',notes:''})
  const form=ref(empty())
  const conflicts=computed(()=>rows.value.filter(r=>r.key!==selected.value?.key && r.data.start<form.value.end && r.data.end>form.value.start))
  const fmt=(time:string)=>time.startsWith(day.value+'T')?time.slice(11):time.replace('T',' ')
  function edit(row?:Item){
    if(editing.value&&!row&&!selected.value)return
    selected.value=row
    form.value=row?{...row.data}:empty()
    editing.value=true;error.value=''
  }
  async function load(op?:string){
    if(busy.value) return
    busy.value=true;error.value=''
    try{
      if(op){
        const row=selected.value
        const target=row?{key:row.key,revision:row.revision}:{}
        await context.call(op,op==='delete'?target:{...target,...form.value})
        if(op!=='delete') day.value=form.value.start.slice(0,10)
        editing.value=false
      }
      rows.value=await context.call<Item[]>('list',{day:day.value,query:query.value,category:category.value})
    }catch(e){error.value=(e as Error).message}
    finally{busy.value=false}
  }
  function step(n:number){
    const d=new Date((day.value||today)+'T12:00')
    d.setDate(d.getDate()+n)
    day.value=dateString(d);void load()
  }
  onMounted(()=>load())
  return { day, query, category, busy, error, rows, selected, editing, form, conflicts, fmt, edit, load, step, today }
}


export const manifest = {
  id:'schedule', version:'2.0', viewApi:1, tools:[1,1],
  operations:['list','edit','delete','create'], summary:'今日安排', action:'新建安排',
  defaultTitle:'日程列表', event:'reveal', views:viewCatalog.views
}
export async function summary(context:ResourceContext){
  const date=new Date()
  const day=new Date(date.getTime()-date.getTimezoneOffset()*60000).toISOString().slice(0,10)
  const items=await context.call<Item[]>('list',{day})
  return {count:items.length, empty:'今天还没有安排',lines:items.slice(0,3).map(i=>({label:i.data.title,detail:i.data.start.slice(11)}))}
}
export function quick(model:ScheduleBindings){ if(!model.editing.value)model.edit() }

// A background edit invalidates the list, never the draft under review.
export async function refresh(model:ScheduleBindings){ await model.load() }
