<script setup lang="ts">
import {computed,ref} from 'vue'
import {family} from '../../../../themes/global'
import {Check, LockKeyhole, LockKeyholeOpen, Settings2, ArrowUp, ArrowDown, Palette, PackagePlus} from '@lucide/vue'
import {profiles as prefs, skin,visual,options,catalog,controllers,installed,safe,packages,pending,change,setPreset,switchTo,resolved,layout} from './manager'
import {defaults} from './resolve'
import type { Feature } from '../../../contracts/internal/desktop'
import type { ThemePack } from '../../../contracts/public/theme'
const {features}=defineProps<{features:Feature[]}>()
const globals=computed(()=>catalog.value.filter(t=>!t.target))
const inspected=ref<ThemePack>()
const val=(e:Event)=>(e.target as HTMLInputElement).value
function chooseView(id:string,theme:string){
  void change(p=>{
    const key=p.global+'/'+id
    if(theme){p.choices[key]=theme;p.remember=true}
    else delete p.choices[key]
  })
}
function lock(id:string){
  void change(p=>{
    if(p.locks[id])delete p.locks[id]
    else p.locks[id]=resolved.value[id].theme.id
  })
}
function visible(id:string){
  const ids=new Set(options.value.hide??[])
  if(ids.has(id)) ids.delete(id);else ids.add(id)
  void setPreset({hide:[...ids]})
}
const ordered=computed(()=>[...features].sort((a,b)=>rank(a.id)-rank(b.id)))
function rank(id:string){const i=options.value.navOrder?.indexOf(id);return i==null||i<0?100:i}
function move(i:number,d:number){
  const ids=ordered.value.map(f=>f.id)
  const next=ids.splice(i,1)[0]
  ids.splice(i+d,0,next)
  void setPreset({navOrder:ids})
}
</script>
<template>
<section class="desk config">
  <div class="row"><h1>外观与个性化</h1><div class="spacer"></div>
    <button class="border" id="reset-theme" :disabled="pending" @click="change(p=>Object.assign(p,defaults()))">恢复默认</button>
    <button id="install-theme" class="primary" :disabled="pending||safe" @click="packages('installTheme')"><PackagePlus :size="15"/>安装主题</button>
  </div>
  <p>外观设置保存在此设备上。使用 Ctrl + Shift + F12 可从宿主恢复安全外观。</p>
  <fieldset :disabled="pending">
    <div class="samples">
      <section v-for="t in globals" :key="t.id" class="sample-box" :class="{current:skin.id===t.id}">
        <button class="mini" :data-dark="family(t)?.dark" :aria-label="'预览'+t.title" @click="inspected=t">
          <i :class="{horizontal:t.layout==='top'}"></i><b></b><em></em><em></em>
        </button>
        <div class="row"><b>{{t.title}}</b><small>{{t.layout==='side'?'侧栏':'顶栏'}}</small><div class="spacer"></div>
          <button class="link" :id="'use-'+t.id" @click="switchTo(t.id)"><Check v-if="skin.id===t.id" :size="15"/>{{skin.id===t.id?'使用中':'应用'}}</button>
        </div>
      </section>
    </div>
    <article v-if="inspected">
      <div class="row"><b>预览 · {{inspected.title}}</b><div class="spacer"></div><button class="border" @click="inspected=undefined">关闭</button>
        <button class="primary" @click="switchTo(inspected.id);inspected=undefined">应用此主题</button></div>
      <div class="mini big" :data-dark="family(inspected)?.dark"><i :class="{horizontal:inspected.layout==='top'}"></i><b></b><em></em><em></em></div>
      <small>布局预览 · v{{inspected.version}} · 不运行主题程序</small>
    </article>
    <article>
      <h2>模块外观</h2>
      <p>锁定的外观在所有主题下保持一致。手动选择会开启组合记忆。</p>
      <div class="row">
        <label><input id="auto" type="checkbox" :checked="prefs.auto" @click.prevent="change(p=>p.auto=!p.auto)">自动匹配适配包</label>
        <label><input id="remember" type="checkbox" :checked="prefs.remember" @click.prevent="change(p=>p.remember=!p.remember)">记忆每套主题的选择</label>
      </div>
      <div class="row line" v-for="f in features.filter(f=>controllers[f.id])" :key="f.id">
        <div><b>{{f.label}}</b><small>{{resolved[f.id]?.theme.title}} · {{resolved[f.id]?.reason}}</small></div>
        <div class="spacer"></div>
        <select :id="'select-'+f.id" :aria-label="f.label+'外观'" :disabled="!!prefs.locks[f.id]"
          :value="prefs.locks[f.id]||(prefs.remember&&prefs.choices[skin.id+'/'+f.id])||''" @change="chooseView(f.id,val($event))">
          <option value="">随全局设置</option>
          <option v-for="t in catalog.filter(t=>t.target===f.id)" :key="t.id" :value="t.id">{{t.title}}</option>
        </select>
        <button class="border" :id="'lock-'+f.id" :aria-pressed="!!prefs.locks[f.id]" @click="lock(f.id)">
          <component :is="prefs.locks[f.id]?LockKeyhole:LockKeyholeOpen" :size="14"/>{{prefs.locks[f.id]?'解锁':'锁定'}}
        </button>
      </div>
    </article>
    <article>
      <h2><Settings2 :size="17"/> {{skin.title}} · 工作区预设</h2>
      <div class="row line"><b>导航布局</b><div class="spacer"></div>
        <button class="border" v-for="l in (['side','top'] as const)" :key="l" :id="'layout-'+l" :aria-pressed="layout===l"
          @click="setPreset({layout:l})">{{l==='side'?'侧边栏':'顶部标签'}}</button>
        <label><input type="checkbox" :checked="options.collapse" @click.prevent="setPreset({collapse:!options.collapse})">折叠导航</label>
      </div>
      <div class="row line"><b>首页卡片与导航顺序</b><div class="spacer"></div>
        <label><input type="checkbox" :checked="options.showAssistant!==false" @click.prevent="setPreset({showAssistant:options.showAssistant===false})">快捷输入</label>
        <label><input type="checkbox" :checked="options.wide" @click.prevent="setPreset({wide:!options.wide})">加宽内容</label>
      </div>
      <div class="row line" v-for="(f,i) in ordered" :key="f.id">
        <label><input type="checkbox" :id="'card-'+f.id" :checked="!options.hide?.includes(f.id)" @click.prevent="visible(f.id)">{{controllers[f.id]?.manifest.summary||f.label}}</label>
        <div class="spacer"></div>
        <button class="icon" aria-label="上移" :disabled="i===0" @click="move(i,-1)"><ArrowUp :size="16"/></button>
        <button class="icon" aria-label="下移" :disabled="i===ordered.length-1" @click="move(i,1)"><ArrowDown :size="16"/></button>
      </div>
      <div class="row line">
        <label>强调色<input type="color" :value="options.accent||skin.accent" @change="setPreset({accent:val($event)})"/></label>
        <label>圆角<input type="range" min="0" max="28" :value="options.radius??skin.radius" @change="setPreset({radius:+val($event)})"/></label>
        <label><input type="checkbox" :checked="options.compact" @click.prevent="setPreset({compact:!options.compact})">紧凑模式</label>
        <small>对比度不足时会自动替换强调色。</small>
      </div>
      <div class="row line">
        <label><input type="checkbox" :checked="options.scene!==false" @click.prevent="setPreset({scene:options.scene===false})">{{visual.scene}}</label>
        <div class="spacer"></div><label>动效时长<input type="range" min="120" max="800" step="20" :value="options.speed??320" @change="setPreset({speed:+val($event)})"/>{{options.speed??320}} ms</label>
      </div>
    </article>
    <article>
      <h2><Palette :size="17"/> 全局显示</h2>
      <div class="row line">
        <label>字体<select :value="prefs.font" @change="change(p=>p.font=val($event))"><option value="system">系统默认</option><option value="serif">宋体</option></select></label>
        <label>字号<select :value="prefs.scale" @change="change(p=>p.scale=+val($event))"><option v-for="n in [90,100,110,125,150,175,200]" :key="n" :value="n">{{n}}%</option></select></label>
        <label><input type="checkbox" id="contrast" :checked="prefs.contrast" @click.prevent="change(p=>p.contrast=!p.contrast)">高对比度</label>
        <label><input type="checkbox" id="reduce" :checked="prefs.reduce" @click.prevent="change(p=>p.reduce=!p.reduce)">减少动效</label>
      </div>
    </article>
    <article v-if="installed.length">
      <h2>本地主题包</h2>
      <div v-for="{pack:t,enabled,hash} in installed" :key="t.id" class="line">
        <div class="row"><b>{{t.title}} · {{t.version}}</b><span>{{t.program?'可编程':'声明式'}}</span><div class="spacer"></div>
          <button :id="'enable-'+t.id" class="border" @click="packages(enabled?'disableTheme':'enableTheme',t.id)">{{enabled?'停用':'启用'}}</button>
          <button class="link" @click="packages('removeTheme',t.id)">卸载</button></div>
        <small>{{t.id}} · SHA-256 {{hash}}</small>
      </div>
    </article>
  </fieldset>
</section>
</template>
<style scoped>
fieldset{min-width:0;padding:0;border:0;margin:0}
.samples{display:grid;grid-template-columns:repeat(auto-fit,minmax(250px,1fr));gap:16px;margin:0 0 20px}
.sample-box{background:var(--surface);border:1px solid var(--line);border-radius:var(--radius);padding:11px 11px 4px}
.sample-box>.row{margin:6px 3px}
.mini{display:grid;grid-template-columns:18% 1fr 1fr;grid-template-rows:20% 1fr 1fr;gap:7px;width:100%;height:125px;padding:11px;background:#e5f0eb!important;border-radius:10px}
.big{height:240px;margin:12px 0}
.mini i,.mini em{height:100%;border-radius:5px;background:#fffc}
.mini i{grid-row:1/4}.mini i.horizontal{grid-row:1;grid-column:1/4}
.mini b{grid-column:span 2;grid-row:span 2;border-radius:6px;height:100%;background:linear-gradient(155deg,#d5eee7 55%,#a3cec4 55% 70%,#54988d 70%)}
.mini:has(.horizontal){grid-template-columns:1fr 1fr}.mini:has(.horizontal) b{grid-row:2}
.mini[data-dark=true]{background:#121e34!important}.mini[data-dark=true] b{background:radial-gradient(circle at 68% 36%,#fffada 4%,transparent 4.6%),linear-gradient(156deg,#24345e 55%,#395087 55% 70%,#50669a 70%)}
.mini[data-dark=true] i,.mini[data-dark=true] em{background:#34425e}
.current,.border[aria-pressed=true]{border-color:var(--accent);box-shadow:inset 0 0 0 1px var(--accent)}
h2{display:flex;align-items:center;gap:8px}
.config input[type=color]{padding:2px;height:30px}
.config input[type=range]{accent-color:var(--accent);padding:0}
</style>
