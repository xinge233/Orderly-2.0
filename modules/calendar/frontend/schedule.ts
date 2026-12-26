import { createApp, h, onMounted, ref, computed } from 'vue'
import type { ResourceContext } from '../../../framework/contracts/public/resource'
import type { EventData, Item, ScheduleBindings } from '../contracts/schedule'
import View from '../themes/default/Schedule.vue'

function bindings(context:ResourceContext):ScheduleBindings {
  const dateString=(d:Date)=>new Date(d.getTime()-60000*d.getTimezoneOffset()).toISOString().slice(0,10)
  const today=dateString(new Date())
  const day=ref(today), query=ref(''), category=ref(''), busy=ref(false), error=ref('')
  const rows=ref<Item[]>([]), selected=ref<Item>(), editing=ref(false)
  const empty=():EventData=>({title:'',start:(day.value||today)+'T09:00',end:(day.value||today)+'T10:00',place:'',category:'',notes:''})
  const form=ref(empty())
  const conflicts=computed(()=>rows.value.filter(r=>r.key!==selected.value?.key && r.data.start<form.value.end && r.data.end>form.value.start))
  const fmt=(time:string)=>time.startsWith(day.value+'T')?time.slice(11):time.replace('T',' ')
  function edit(row?:Item){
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

export function mount(element:HTMLElement, context:ResourceContext){
  const app=createApp({
    setup(){
      const model=bindings(context)
      return ()=>h(View,{model})
    }
  })
  app.mount(element)
  return ()=>app.unmount()
}
