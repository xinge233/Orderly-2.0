<script setup lang="ts">
import {ref,onMounted} from 'vue'
import {ArchiveRestore,CloudOff, PanelsTopLeft, Network, PackageOpen, Activity, ChevronRight, Check} from '@lucide/vue'
import {desktop as state,settings} from './system'

const digest=ref(''),busy=ref(false),error=ref(''),notice=ref('')
async function act(action:string,fields:Record<string,unknown>={}){
  if(busy.value)return
  error.value='';notice.value='';busy.value=true
  try{
    await settings(action,fields)
    notice.value=state.value?.message??''
  }catch(e){error.value=(e as Error).message}
  finally{busy.value=false}
}
const switches=[
  {key:'offline',title:'离线模式',info:'停用云端助手与在线更新，断开外部服务并暂停原生扩展。退出离线后需手动重连。'},
  {key:'floating',title:'显示桌面悬浮球',info:'从桌面打开工作台、安排或助手。'},
  {key:'resident',title:'关闭后驻留托盘',info:'首页空闲且没有草稿或待办操作时释放界面。可从托盘菜单完全退出归序。'}
] as const
onMounted(()=>act('system'))
</script>
<template>
<section class="panel system" :aria-busy="busy">
  <div class="row"><h1>系统设置</h1><div class="spacer"></div><small v-if="state">归序 2.0 · {{state.build}}</small></div>
  <p v-if="error" role="alert">{{error}}</p>
  <p v-if="busy" role="status">正在处理，请留意本机确认窗口…</p>
  <p v-else-if="notice" role="status"><Check :size="17"/> {{notice}}</p>
  <template v-if="state">
    <article>
      <div class="setting" v-for="s in switches" :key="s.key">
        <component :is="s.key==='offline'?CloudOff:PanelsTopLeft" :size="20"/>
        <div><h3>{{s.title}}</h3><small>{{s.info}}</small></div>
        <button class="toggle" :id="'setting-'+s.key" :aria-label="s.title" role="switch" :aria-checked="state[s.key]"
          :disabled="busy" @click="act('option',{key:s.key,enable:!state[s.key]})"><i/></button>
      </div>
    </article>
    <article>
      <h2><Network :size="19"/> 本机 MCP 写入试点</h2>
      <p>仅允许已配对的客户端提出新建安排请求。每次都需要你在本机确认，授权随连接结束。不会提供已有安排列表。</p>
      <div class="row">
        <button id="pair-write" class="border" :disabled="busy" @click="act('shareCreate')">{{state.paired?'重新配对':'配对客户端'}}</button>
        <button v-if="state.paired" class="border" :disabled="busy" @click="act('stopCreate')">撤销连接</button>
        <small>{{state.paired||'关闭'}}</small><div class="spacer"></div><button class="link" :disabled="busy" @click="act('system')">刷新状态</button>
      </div>
    </article>
    <article>
      <h2><PackageOpen :size="19"/> 版本与更新</h2>
      <p>手动检查 GitHub 正式发行包。经你确认后安装到当前用户目录，保留个人资料和 ZIP 运行目录。</p>
      <button id="check-release" class="border" :disabled="busy||!state.canUpdate||state.offline" @click="act('github')">检查 GitHub 更新</button>
      <p v-if="!state.canUpdate">当前构建没有安装器，请使用完整发行版。</p>
      <details v-else><summary>从本地 ZIP 安装或升级</summary>
        <p>仅使用可信的发行包。先核对独立获取的 SHA-256，文件摘要无法证明发布者身份。</p>
        <div class="row">
          <input v-model.trim="digest" placeholder="粘贴 64 位 SHA-256 校验值" aria-label="更新包校验值" maxlength="64"/>
          <button id="import-release" class="border" :disabled="busy||!(/^[a-f0-9]{64}$/i.test(digest))" @click="act('localPackage',{digest})">选择 ZIP<ChevronRight :size="16"/></button>
        </div>
      </details>
    </article>
    <article>
      <h2><ArchiveRestore :size="19"/> 资料备份与还原</h2>
      <p>备份当前工作区数据库，不包含实际文件。备份未加密，请妥善保管。还原仅限本资料目录，会退出归序并清除授权。</p>
      <button id="backup" class="border" :disabled="busy" @click="act('backup')">创建备份</button>
      <button id="restore" class="link" :disabled="busy" @click="act('restore')">选择备份并还原</button>
    </article>
    <article>
      <h2><Activity :size="19"/> 故障诊断</h2>
      <p>导出前可以核对内容。报告仅含版本、功能开关、资源与计数，保存在本机。外观异常可按 Ctrl + Shift + F12 恢复。</p>
      <button id="support" class="border" :disabled="busy" @click="act('report')">预览并导出报告</button>
    </article>
  </template>
</section>
</template>
<style scoped>
.system{max-width:900px;margin:auto}
.system h2,.system [role=status]{display:flex;align-items:center;gap:10px}
.setting{display:grid;grid-template-columns:24px 1fr auto;align-items:center;gap:14px;padding:17px 0}
.setting+.setting{border-top:1px solid var(--line)}
.setting h3{margin:0 0 6px}
.setting svg,h2 svg,.system [role=status]{color:var(--accent)}
.setting button.toggle{border:none;display:flex;align-items:center;justify-content:flex-start;min-width:46px;width:46px;height:26px;border-radius:20px;background:var(--muted);padding:4px}
.toggle i{flex:none;width:18px;height:18px;border-radius:50%;background:white}
.setting button.toggle[aria-checked=true]{background:var(--accent);justify-content:flex-end}
.toggle[aria-checked=true] i{background:var(--on-accent)}
.system input{min-width:150px;flex:1}
.system summary{cursor:pointer;margin:18px 0 0;color:var(--accent)}
</style>
