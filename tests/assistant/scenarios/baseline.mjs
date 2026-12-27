// 场景：导出面与纯函数基线
import assert from 'node:assert/strict'
import * as assistant from '../../../modules/assistant/frontend/local.ts'
import { NOW, test } from '../harness.mjs'

const {parseLocal} = assistant

test('模块运行时只导出 parseLocal，类型 LocalIntent 在编译期擦除', () => {
  assert.deepEqual(Object.keys(assistant).sort(), ['parseLocal'])
  assert.equal(typeof parseLocal, 'function')
})

test('测试基准时间确为本地 2026-12-27 周日，不依赖 UTC', () => {
  assert.equal(NOW.getFullYear(), 2026)
  assert.equal(NOW.getMonth(), 11)
  assert.equal(NOW.getDate(), 27)
  assert.equal(NOW.getDay(), 0)
  assert.equal(NOW.getHours(), 5)
})

test('不修改传入的 now，重复调用结果稳定，缺省 now 可直接调用', () => {
  const before = NOW.getTime()
  const a = parseLocal('新建日程 明天下午3点到4点 项目评审', NOW)
  const b = parseLocal('新建日程 明天下午3点到4点 项目评审', NOW)
  assert.deepEqual(a, b)
  assert.equal(NOW.getTime(), before)
  assert.deepEqual(parseLocal('打开日程'), {kind: 'open', page: 'schedule'})
})
