import type { Ref } from 'vue'
export interface Entry {path:string;folder:boolean;size:number;modified:string;hash?:string}

export interface ExplorerBindings {
  path:Ref<string>; mode:Ref<string>; query:Ref<string>; ext:Ref<string>
  min:Ref<number|undefined>; max:Ref<number|undefined>
  rows:Ref<Entry[]>; selected:Ref<string[]>; skipped:Ref<number>
  target:Ref<string>; overwrite:Ref<boolean>; busy:Ref<boolean>; error:Ref<string>
  info:Ref<string>; command:Ref<string>; labels:Record<string,string>
  root:string|null
  chooseRoot():Promise<void>
  prepare(action:string):void
  run(op?:'info',args?:Record<string,unknown>):Promise<void>
  browse(folder:string,view?:string):void
  apply():Promise<void>
}
