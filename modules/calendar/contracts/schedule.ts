import type { Ref } from 'vue'
export interface EventData {title:string;start:string;end:string;place:string;category:string;notes:string}
export interface Item {key:string;revision:number;data:EventData}

export interface ScheduleBindings {
  day:Ref<string>; query:Ref<string>; category:Ref<string>; today:string
  busy:Ref<boolean>; error:Ref<string>; rows:Ref<Item[]>; selected:Ref<Item|undefined>
  editing:Ref<boolean>; form:Ref<EventData>; conflicts:Readonly<Ref<Item[]>>
  fmt(time:string):string
  edit(row?:Item):void
  load(op?:'create'|'edit'|'delete'):Promise<void>
  step(n:number):void
}
