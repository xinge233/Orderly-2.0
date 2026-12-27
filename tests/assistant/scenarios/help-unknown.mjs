// 场景：帮助、未知输入与只读多动作
import assert from 'node:assert/strict'
import { NOW, expectClarify, expectIntent, expectUsage, test } from '../harness.mjs'
import { parseLocal } from '../../../modules/assistant/frontend/local.ts'

test('显式帮助：返回使用说明（不是澄清）', () => {
  for (const input of [
    '帮助', 'help', 'HELP', '怎么用', '如何使用', '你能做什么', '你可以帮我做什么',
    '怎么新建日程', '如何搜索文件', '新建日程怎么弄', '你能新建日程吗', '有哪些功能',
  ]) expectUsage(input)
})

test('使用说明明确离线边界与仅新建日程写入', () => {
  const r = parseLocal('帮助', NOW)
  assert.equal(r.kind, 'help')
  assert.ok(r.message.includes('不会连接云端'))
  assert.ok(r.message.includes('只新建一个日程'))
  assert.ok(r.message.includes('除新建日程外'))
})

test('未知输入安全返回 unknown', () => {
  for (const input of ['', '   ', '\n\t', '你好', '谢谢', '今天天气怎么样', '播放音乐', '打开', '明天', '嗯嗯好的', '搜索预算']) {
    expectIntent(input, {kind: 'unknown'})
  }
})

test('多动作的非新建请求：明确澄清或安全 unknown，不误执行其中一个', () => {
  for (const input of [
    '打开文件并搜索预算',
    '打开日程并打开文件',
    '打开文件，搜索文件 预算',
    '查看明天的日程并打开外观设置',
    '打开文件并查看今天的日程',
    '搜索文件 预算 然后打开首页',
    '搜索文件预算，再搜索文件 合同',
    '明天有什么安排，顺便打开日程',
  ]) {
    const r = parseLocal(input, NOW)
    assert.ok(r.kind === 'help' || r.kind === 'unknown', `输入「${input}」多动作不得输出单一执行意图：${JSON.stringify(r)}`)
    if (r.kind === 'help') assert.ok(r.message.startsWith('需要澄清：'), `输入「${input}」：${r.message}`)
  }
  expectClarify('查看明天的日程并打开外观设置', /一次只能执行一个操作/)
  expectClarify('搜索文件 预算 然后打开首页', /一次只能执行一个操作/)
  expectClarify('打开日程并打开文件', /一次只能执行一个操作/)
})
