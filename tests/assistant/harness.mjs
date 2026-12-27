// 归序 2.0 · 离线助手规则测试公共工具（固定本地时间 + 虚构样例）
// 各场景套件只登记用例；rules.mjs 统一顺序执行并汇总结果。
import assert from 'node:assert/strict'
import { parseLocal } from '../../modules/assistant/frontend/local.ts'

// 固定本地时间：2026-12-27（周日）05:33，避免依赖运行时的当前时间与时区。
export const NOW = new Date(2026, 11, 27, 5, 33, 0)
export const NOW_AFTERNOON = new Date(2026, 11, 27, 14, 0, 0)
export const USAGE_START = '我是归序离线助手'
export const CLARIFY_START = '需要澄清：'

export const tests = []
export const test = (name, fn) => { tests.push([name, fn]) }

const msgOf = r => (r && typeof r.message === 'string' ? r.message : '')

export function expectIntent(input, expected, now = NOW) {
  assert.deepEqual(parseLocal(input, now), expected, `输入「${input}」`)
}

export function expectUsage(input, now = NOW) {
  const r = parseLocal(input, now)
  assert.equal(r.kind, 'help', `输入「${input}」应返回帮助，实际 ${JSON.stringify(r)}`)
  assert.ok(r.message.startsWith(USAGE_START), `输入「${input}」应返回使用说明，实际「${msgOf(r)}」`)
  for (const word of ['新建日程', '查看日程', '搜索文件', '打开页面', '帮助']) {
    assert.ok(r.message.includes(word), `使用说明应提到「${word}」`)
  }
}

export function expectClarify(input, pattern, now = NOW) {
  const r = parseLocal(input, now)
  assert.equal(r.kind, 'help', `输入「${input}」应要求澄清（help），实际 ${JSON.stringify(r)}`)
  assert.ok(r.message.startsWith(CLARIFY_START), `输入「${input}」应是澄清而非使用说明，实际「${r.message}」`)
  assert.notEqual(r.kind, 'create', `澄清场景绝不能产生 create：${input}`)
  if (pattern) assert.match(r.message, pattern, `输入「${input}」澄清内容`)
}

export function expectCreate(input, expected, now = NOW) {
  const r = parseLocal(input, now)
  assert.deepEqual(r, {kind: 'create', ...expected}, `输入「${input}」`)
  assert.match(r.start, /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/)
  assert.match(r.end, /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/)
}

/** 逐条断言绝不产生写入提案（create）；被拦截时必须是澄清（help）或安全 unknown。 */
export function expectNoWrite(inputs, now = NOW) {
  for (const input of inputs) {
    const r = parseLocal(input, now)
    assert.notEqual(r.kind, 'create', `输入「${input}」绝不能生成写入提案：${JSON.stringify(r)}`)
    assert.ok(r.kind === 'help' || r.kind === 'unknown', `输入「${input}」应是澄清或 unknown：${JSON.stringify(r)}`)
    if (r.kind === 'help') assert.ok(r.message.startsWith(CLARIFY_START), `输入「${input}」：${r.message}`)
  }
}
