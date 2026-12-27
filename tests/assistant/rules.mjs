// 归序 2.0 · 离线助手本地规则测试入口
// 运行：node tests/assistant/rules.mjs（Node 24 直接加载 TypeScript 源码）
// 用例按场景拆在 ./scenarios/*.mjs，共用断言工具在 ./harness.mjs；本文件只负责汇总与报告。
import { tests } from './harness.mjs'
import './scenarios/baseline.mjs'
import './scenarios/navigation.mjs'
import './scenarios/agenda.mjs'
import './scenarios/search.mjs'
import './scenarios/create.mjs'
import './scenarios/create-clarify.mjs'
import './scenarios/read-only.mjs'
import './scenarios/help-unknown.mjs'
import './scenarios/negation.mjs'

let passed = 0
const failures = []

for (const [name, fn] of tests) {
  try {
    await fn()
    passed++
    console.log(`PASS ${name}`)
  } catch (error) {
    failures.push({ name, error })
    console.log(`FAIL ${name}`)
    console.log(error && error.stack ? error.stack : String(error))
  }
}

if (failures.length > 0) {
  console.log(`\n${passed}/${tests.length} 条通过，${failures.length} 条失败`)
  for (const f of failures) console.log(`  - ${f.name}`)
  process.exitCode = 1
} else {
  console.log(`\n${passed}/${tests.length} 条测试全部通过`)
}
