// 场景：按关键词搜索文件（只读 search）
import assert from 'node:assert/strict'
import { NOW, expectClarify, expectIntent, test } from '../harness.mjs'
import { parseLocal } from '../../../modules/assistant/frontend/local.ts'

test('搜索文件：基础写法与冒号/引号', () => {
  expectIntent('搜索文件 预算', {kind: 'search', keyword: '预算'})
  expectIntent('搜索文件：预算报告', {kind: 'search', keyword: '预算报告'})
  expectIntent('搜索文件 “年度 报告”', {kind: 'search', keyword: '年度 报告'})
  expectIntent("搜索文件 '预算'", {kind: 'search', keyword: '预算'})
  expectIntent('搜索文件 预算吧', {kind: 'search', keyword: '预算'})
})

test('搜索文件：“文件里的/在文件里/文件中”语序', () => {
  expectIntent('搜索文件里的预算', {kind: 'search', keyword: '预算'})
  expectIntent('在文件里搜索预算', {kind: 'search', keyword: '预算'})
  expectIntent('在文件中找发票', {kind: 'search', keyword: '发票'})
  expectIntent('帮我找一下文件里的差旅报销', {kind: 'search', keyword: '差旅报销'})
  expectIntent("在文件里搜索'合同'", {kind: 'search', keyword: '合同'})
})

test('搜索文件：关键词在前的描述式写法', () => {
  expectIntent('查找包含预算的文件', {kind: 'search', keyword: '预算'})
  expectIntent('找一下关于合同的文档', {kind: 'search', keyword: '合同'})
  expectIntent('帮我搜一下预算相关的文件', {kind: 'search', keyword: '预算'})
  expectIntent('搜索文件名包含报销的文件', {kind: 'search', keyword: '报销'})
  expectIntent('查找文件名为员工手册的文件', {kind: 'search', keyword: '员工手册'})
  expectIntent('搜索预算文件', {kind: 'search', keyword: '预算'})
  expectIntent('帮我搜一下关于合同的文档', {kind: 'search', keyword: '合同'})
})

test('搜索文件：文件搜索/按关键词等界面式写法', () => {
  expectIntent('文件搜索 年度总结', {kind: 'search', keyword: '年度总结'})
  expectIntent('文件搜索：年度总结', {kind: 'search', keyword: '年度总结'})
  expectIntent('按关键词搜文件 报销', {kind: 'search', keyword: '报销'})
  expectIntent('关键词搜索文件：合同', {kind: 'search', keyword: '合同'})
})

test('搜索文件：缺少关键词要澄清，不产生空搜索', () => {
  for (const input of ['搜索文件', '找一下文件', '文件搜索', '按关键词搜文件', '搜索文件 。', '在文件里搜索']) {
    expectClarify(input, /关键词/)
  }
})

test('非文件搜索不输出 search（离线不转云、不猜关键词）', () => {
  for (const input of ['搜索预算', '搜索一下明天天气', '删除文件', '文件在哪', '帮我找明天的日程']) {
    const r = parseLocal(input, NOW)
    assert.notEqual(r.kind, 'search', `输入「${input}」不应变成文件搜索：${JSON.stringify(r)}`)
  }
})
