// 场景：打开指定页面（open）
import assert from 'node:assert/strict'
import { NOW, expectIntent, test } from '../harness.mjs'
import { parseLocal } from '../../../modules/assistant/frontend/local.ts'

test('打开日程：打开日程 / 打开日历 / 进入日程页面', () => {
  expectIntent('打开日程', {kind: 'open', page: 'schedule'})
  expectIntent('打开日历', {kind: 'open', page: 'schedule'})
  expectIntent('进入日程页面', {kind: 'open', page: 'schedule'})
  expectIntent('看看日程', {kind: 'open', page: 'schedule'})
})

test('打开文件：打开文件 / 进入文件页 / 查看文件管理页面', () => {
  expectIntent('打开文件', {kind: 'open', page: 'files'})
  expectIntent('进入文件页', {kind: 'open', page: 'files'})
  expectIntent('查看文件管理页面', {kind: 'open', page: 'files'})
  expectIntent('打开文档', {kind: 'open', page: 'files'})
})

test('打开首页：打开首页 / 回到主页 / 返回首页', () => {
  expectIntent('打开首页', {kind: 'open', page: 'home'})
  expectIntent('回到主页', {kind: 'open', page: 'home'})
  expectIntent('返回首页', {kind: 'open', page: 'home'})
  expectIntent('回首页', {kind: 'open', page: 'home'})
})

test('打开历史：打开历史记录 / 查看历史页面', () => {
  expectIntent('打开历史记录', {kind: 'open', page: 'history'})
  expectIntent('查看历史页面', {kind: 'open', page: 'history'})
  expectIntent('切换到历史记录', {kind: 'open', page: 'history'})
})

test('打开外观：打开外观设置 / 进入主题设置 / 打开外观', () => {
  expectIntent('打开外观设置', {kind: 'open', page: 'appearance'})
  expectIntent('进入主题设置', {kind: 'open', page: 'appearance'})
  expectIntent('打开外观', {kind: 'open', page: 'appearance'})
})

test('打开页面容忍礼貌用语、句末语气和标点', () => {
  expectIntent('请帮我打开首页。', {kind: 'open', page: 'home'})
  expectIntent('能不能帮我切到外观设置？', {kind: 'open', page: 'appearance'})
  expectIntent('麻烦打开我的文件页吧', {kind: 'open', page: 'files'})
  expectIntent('帮助我打开文件', {kind: 'open', page: 'files'})
  expectIntent('去日程页！', {kind: 'open', page: 'schedule'})
})

test('打开页面必须完整匹配：未知页面或夹带其他内容不输出 open', () => {
  for (const input of ['打开设置', '打开', '打开日程设置', '打开提醒页面', '打开个人中心']) {
    const r = parseLocal(input, NOW)
    assert.notEqual(r.kind, 'open', `输入「${input}」不应误开页面：${JSON.stringify(r)}`)
  }
})
