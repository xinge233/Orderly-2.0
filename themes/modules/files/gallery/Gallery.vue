<script setup lang="ts">
import type { ExplorerBindings } from '../../../../modules/files/contracts/explorer'
const { model }=defineProps<{model:ExplorerBindings}>()
const { path, mode, query, ext, min, max, rows, selected, skipped, target, overwrite, busy, error, info, command, labels, prepare, run, browse, apply, root, chooseRoot }=model
function selectFile(id:string){
  selected.value=selected.value.includes(id)?selected.value.filter(s=>s!==id):[...selected.value,id]
  prepare('')
}
</script>
<template>
<div class="gallery" :aria-busy="busy">
  <div class="row"><h1>文件画廊</h1><div class="spacer"></div>
    <button id="pick-root" class="border" @click="chooseRoot">{{root?'更换目录':'选择工作目录'}}</button>
    <button class="primary" v-if="root" @click="prepare('mkdir')">＋ 新建目录</button></div>
  <p>{{root||'选择一个独立的本地文件夹后，归序才能列出和整理其中的文件。'}}</p>
  <div v-if="!root" class="empty"><svg width="104" height="87" viewBox="0 0 120 100" aria-hidden="true"><path d="M6 80V16Q6 9 15 9H48L60 21H102Q112 21 112 30V83Z" fill="var(--accent)" opacity=".65"/><path d="M12 84 25 35H119L105 88H10Z" fill="var(--accent)"/></svg><b>尚未授权访问文件</b><span>支持搜索、内容查重、批量整理和撤销</span></div>
  <template v-else>
    <form class="row" @submit.prevent="browse(path,'search')">
      <input class="spacer" v-model="query" placeholder="搜索当前目录及子目录"/>
      <input class="narrow" v-model="ext" placeholder="扩展名"/>
      <input class="narrow" type="number" min="0" v-model="min" placeholder="最小 B"/>
      <input class="narrow" type="number" min="0" v-model="max" placeholder="最大 B"/>
      <button class="border">搜索</button>
      <button class="border" type="button" @click="browse(path,'duplicates')">内容查重</button>
    </form>
    <div class="row line">
      <button class="link" @click="browse('')">根目录</button>{{path}}
      <button v-if="path" class="link" @click="browse(path.split('\\').slice(0,-1).join('\\'))">上一级</button>
      <div class="spacer"></div><span class="quiet">{{rows.length}} 项 · 跳过 {{skipped}} 项</span>
      <button class="link" @click="browse(path)">刷新列表</button>
    </div>
    <div class="row line" v-if="selected.length">已选 {{selected.length}} / 32
      <button class="link" v-if="selected.length===1" @click="prepare('rename')">重命名</button>
      <button class="link" v-for="op in ['copy','move','recycle']" :key="op" @click="prepare(op)">{{labels[op]}}</button>
    </div>
    <form class="row line" v-if="command" @submit.prevent="apply">
      <b>{{labels[command]}}</b>
      <input v-if="command!=='recycle'" class="spacer" v-model="target" required
        :placeholder="['rename','mkdir'].includes(command)?'新名称':selected.length>1?'目标目录，相对授权根':'目标路径，含文件名，相对授权根'"/>
      <label v-if="['copy','move'].includes(command)"><input type="checkbox" v-model="overwrite"/>备份并覆盖</label>
      <button class="border" type="button" @click="prepare('')">取消</button>
      <button class="primary" :disabled="busy">预览操作</button>
    </form>
    <p v-if="info">{{info}}</p>
    <div v-if="error" role="alert">{{error}}</div>
    <div v-if="!rows.length&&!busy&&!error" class="empty">此处没有符合条件的文件</div>
    <div class="tiles">
      <section v-for="r in rows" :key="r.path" :class="{chosen:selected.includes(r.path)}">
        <button class="tile" :aria-pressed="selected.includes(r.path)" :disabled="!r.folder&&selected.length>=32&&!selected.includes(r.path)"
          @click="r.folder?browse(r.path):selectFile(r.path)">
          <svg width="50" height="50" viewBox="0 0 48 48" fill="none" aria-hidden="true">
            <g v-if="r.folder"><path fill="currentColor" opacity=".55" d="M2 37V11Q2 7 7 7H20L25 12H40Q44 12 44 16V36Z"/>
            <path fill="currentColor" d="M4 38 10 18H48L42 40H4Z"/></g>
            <g v-else><path d="M8 4H28L40 16V44H8Z" fill="currentColor" opacity=".15"/><path d="M8 4H28L40 16V44H8ZM28 4V16H40M15 25H33M15 32H27" stroke="currentColor" stroke-width="2"/></g>
          </svg>
          <b>{{r.path}}</b>
          <small>{{r.folder?'目录':r.size.toLocaleString()+' B'}} · {{new Date(r.modified).toLocaleDateString()}}</small>
        </button>
        <span v-if="r.hash" class="tag">{{r.hash.slice(0,12)}}</span>
        <button v-if="!r.folder" class="link" @click="run('info',{path:r.path})">查看摘要</button>
      </section>
    </div>
  </template>
</div>
</template>
<style scoped>
.narrow{width:96px}
.tiles{display:grid;gap:14px;margin-top:16px;grid-template-columns:repeat(auto-fill,minmax(165px,1fr))}
.tiles section{display:grid;justify-items:center;border:1px solid var(--line);background:var(--surface);border-radius:var(--radius);padding:8px}
.tiles section.chosen{border-color:var(--accent);background:var(--wash);box-shadow:inset 0 0 0 1px var(--accent)}
.tile{width:100%;flex-direction:column;padding:14px 4px;overflow-wrap:anywhere}.tile svg{color:var(--accent)}
</style>
