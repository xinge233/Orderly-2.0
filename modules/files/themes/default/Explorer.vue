<script setup lang="ts">
import type { ExplorerBindings } from '../../contracts/explorer'
const { model }=defineProps<{model:ExplorerBindings}>()
const { path, mode, query, ext, min, max, rows, selected, skipped, target, overwrite, busy, error, info, command, labels, prepare, run, browse, apply, root, chooseRoot }=model
</script>
<template>
<div class="files" :aria-busy="busy">
  <div class="row"><h1>文件管理</h1><div class="spacer"></div>
    <button id="pick-root" class="border" @click="chooseRoot">{{root?'更换目录':'选择工作目录'}}</button>
    <button class="primary" v-if="root" @click="prepare('mkdir')">＋ 新建目录</button></div>
  <p>{{root||'选择一个独立的本地文件夹后，归序才能列出和整理其中的文件。'}}</p>
  <div v-if="!root" class="empty"><b>尚未授权访问文件</b><span>支持搜索、内容查重、批量整理和撤销</span></div>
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
    <div class="row line" v-for="r in rows" :key="r.path">
      <button v-if="r.folder" class="link" @click="browse(r.path)">▸ {{r.path}}</button>
      <label v-else class="spacer"><input type="checkbox" :value="r.path" v-model="selected" @change="prepare('')"
        :disabled="selected.length>=32&&!selected.includes(r.path)"/>{{r.path}}</label>
      <span v-if="r.hash" class="tag">{{r.hash.slice(0,12)}}</span>
      <small v-if="!r.folder">{{r.size.toLocaleString()}} B</small>
      <small>{{new Date(r.modified).toLocaleString()}}</small>
      <button v-if="!r.folder" class="link" @click="run('info',{path:r.path})">摘要</button>
    </div>
  </template>
</div>
</template>
<style scoped>
.narrow{width:92px}
.files label.spacer{color:inherit;gap:10px;font-size:14px;cursor:pointer}
.files .row.line{padding-block:12px}
</style>
