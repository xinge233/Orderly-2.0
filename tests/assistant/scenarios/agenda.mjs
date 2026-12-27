// 场景：查看日程（只读 agenda）与日期边界
import assert from 'node:assert/strict'
import { NOW, expectClarify, expectIntent, test } from '../harness.mjs'
import { parseLocal } from '../../../modules/assistant/frontend/local.ts'

test('查看日程：今天/明天/后天/大后天', () => {
  expectIntent('今天有什么安排', {kind: 'agenda', date: '2026-12-27'})
  expectIntent('明天有什么日程', {kind: 'agenda', date: '2026-12-28'})
  expectIntent('后天有哪些安排', {kind: 'agenda', date: '2026-12-29'})
  expectIntent('大后天有什么安排', {kind: 'agenda', date: '2026-12-30'})
})

test('查看日程：今日/明日/今晚等常用说法', () => {
  expectIntent('今日议程', {kind: 'agenda', date: '2026-12-27'})
  expectIntent('查看明日的日程', {kind: 'agenda', date: '2026-12-28'})
  expectIntent('今晚有什么安排', {kind: 'agenda', date: '2026-12-27'})
  expectIntent('明天的安排是什么', {kind: 'agenda', date: '2026-12-28'})
  expectIntent('今天下午有什么安排', {kind: 'agenda', date: '2026-12-27'})
  expectIntent('明天下午3点到4点有什么安排', {kind: 'agenda', date: '2026-12-28'})
})

test('查看日程：普通语句只读，不触发 create', () => {
  for (const input of ['明天下午3点到4点有会议', '明天的会议取消吗', '查看明天的日程', '明天的日程是什么']) {
    const r = parseLocal(input, NOW)
    assert.equal(r.kind, 'agenda', `输入「${input}」：${JSON.stringify(r)}`)
    assert.notEqual(r.kind, 'create')
  }
})

test('查看日程：完整中文年月日与数字年月日', () => {
  expectIntent('2026年12月28日有什么日程', {kind: 'agenda', date: '2026-12-28'})
  expectIntent('查看2026年12月29日的安排', {kind: 'agenda', date: '2026-12-29'})
  expectIntent('二〇二六年十二月二十八日有什么安排', {kind: 'agenda', date: '2026-12-28'})
  expectIntent('2026年十二月三十一号有什么安排', {kind: 'agenda', date: '2026-12-31'})
})

test('查看日程：ISO 与斜杠日期', () => {
  expectIntent('查看2026-12-29的日程', {kind: 'agenda', date: '2026-12-29'})
  expectIntent('2027/1/3有什么会议', {kind: 'agenda', date: '2027-01-03'})
  expectIntent('12/28有什么日程', {kind: 'agenda', date: '2026-12-28'})
  expectIntent('2028.2.29有什么日程', {kind: 'agenda', date: '2028-02-29'})
})

test('查看日程：月日（含中文数字）省略年份，已过则取下一次', () => {
  expectIntent('12月30日有什么安排', {kind: 'agenda', date: '2026-12-30'})
  expectIntent('十二月三十一日有什么安排', {kind: 'agenda', date: '2026-12-31'})
  expectIntent('1月2日有什么安排', {kind: 'agenda', date: '2027-01-02'})
  expectIntent('2月29日有什么安排', {kind: 'agenda', date: '2028-02-29'})
})

test('查看日程：明确年份的过去日期仍可查询', () => {
  expectIntent('2020-01-01有什么日程', {kind: 'agenda', date: '2020-01-01'})
})

test('查看日程：本周/下周/上周与裸周几', () => {
  expectIntent('本周日有什么安排', {kind: 'agenda', date: '2026-12-27'})
  expectIntent('本周一有什么安排', {kind: 'agenda', date: '2026-12-21'})
  expectIntent('这周五有什么安排', {kind: 'agenda', date: '2026-12-25'})
  expectIntent('下周一有什么安排', {kind: 'agenda', date: '2026-12-28'})
  expectIntent('下周三有什么安排', {kind: 'agenda', date: '2026-12-30'})
  expectIntent('下星期三的议程', {kind: 'agenda', date: '2026-12-30'})
  expectIntent('上个星期五有什么安排', {kind: 'agenda', date: '2026-12-18'})
  expectIntent('周三有什么安排', {kind: 'agenda', date: '2026-12-30'})
  expectIntent('周天有什么安排', {kind: 'agenda', date: '2026-12-27'})
})

test('查看日程：无效日期要澄清，绝不猜测或回退', () => {
  for (const input of [
    '2026-02-30有什么安排',
    '2027年2月29日有什么安排',
    '2月30日有什么安排',
    '13月5日有什么安排',
    '2026-13-01有什么日程',
    '2026-00-10有什么日程',
  ]) expectClarify(input, /日期无效/)
})

test('查看日程：多个日期、模糊时段要澄清', () => {
  expectClarify('今天和明天有什么安排', /一次只能指定一个日期/)
  expectClarify('本周三和明天的日程', /一次只能指定一个日期/)
  expectClarify('下周有什么安排', /具体是哪一天/)
  expectClarify('周末有什么安排', /具体是哪一天/)
  expectClarify('这个月有什么日程', /具体是哪一天/)
  expectClarify('12月有什么安排', /具体是哪一天/)
  expectClarify('每周三有什么安排', /具体是哪一天/)
})
