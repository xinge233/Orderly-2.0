export type Layout='side'|'top'
/** Legacy built-in view names; a module may also declare any lowercase variant id. */
export type View='default'|'alternate'|(string & {})
export type Slot='banner'|'home'|'toolbar'|'assistant'|'floating'
export interface ThemePack {
  id:string; title:string; version:string; api:number; base:string; target?:string
  slots?:Slot[]; event?:string; match?:string; accent?:string; layout?:Layout; radius?:number; program?:string
}
export interface Installation {pack:ThemePack;enabled:boolean;path:string;hash:string}
export interface Profile {
  schema:1; global:string; remember:boolean; auto:boolean; reduce:boolean; contrast:boolean
  scale:number; font:string; locks:Record<string,string>; choices:Record<string,string>
  last:Record<string,string>; presets:Record<string,Preset>
}
export interface Preset {
  layout?:Layout; accent?:string; radius?:number; compact?:boolean; scene?:boolean
  reverse?:boolean; hide?:string[]; collapse?:boolean; speed?:number; wide?:boolean
  showAssistant?:boolean; navOrder?:string[]; moduleScale?:number
}
export interface DesktopEntry {
  slot:'floating'; label:string; open(page:string):void
  subscribe(listener:(appearance:{accent:string;reduce:boolean})=>void):()=>void
}
