// 场景：只读查询不被写入请求伪装（能力边界）
import assert from 'node:assert/strict'
import { NOW, expectClarify, expectIntent, test } from '../harness.mjs'
import { parseLocal } from '../../../modules/assistant/frontend/local.ts'

test('删除/取消/修改日程的祈使请求不伪装成只读议程，明确说明能力边界', () => {
  for (const input of [
    '把明天的会议取消',
    '取消明天下午3点到4点的会议',
    '删除明天下午3点到4点的会议',
    '查看明天的日程并删除',
    '把明天的会议改到后天下午3点到4点',
  ]) {
    expectClarify(input, /只能新建日程/)
    assert.notEqual(parseLocal(input, NOW).kind, 'agenda')
    assert.notEqual(parseLocal(input, NOW).kind, 'create')
  }
  // 只读的疑问句仍按议程查询处理
  expectIntent('明天的会议取消吗', {kind: 'agenda', date: '2026-12-28'})
  expectIntent('明天的会议取消了吗', {kind: 'agenda', date: '2026-12-28'})
  expectIntent('明天的会议是否取消', {kind: 'agenda', date: '2026-12-28'})
})

test('没有明确创建线索的陈述/查询不产生 create', () => {
  for (const input of [
    '明天下午3点到4点开会',
    '明天下午3点开会',
    '记得明天下午3点到4点开会',
    '会议安排：明天下午3点到4点',
    '工作安排：明天下午3点到4点 项目评审',
    '明天的会议取消吗',
    '删除明天下午3点到4点的会议',
    '提醒我明天下午3点开会',
    '明天下午3点到4点有会议',
  ]) {
    const r = parseLocal(input, NOW)
    assert.notEqual(r.kind, 'create', `输入「${input}」不应误建日程：${JSON.stringify(r)}`)
  }
})
