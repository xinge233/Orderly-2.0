// 归序 2.0 · 离线助手中文规则解析单元测试
// 运行：node tests/assistant/rules.mjs   （Node 24 直接加载 TS，无额外依赖）
import assert from 'node:assert/strict'
import * as assistant from '../../modules/assistant/frontend/local.ts'

const {parseLocal} = assistant

// 固定本地时间：2026-12-27（周日）05:33，避免依赖运行时的当前时间与时区。
const NOW = new Date(2026, 11, 27, 5, 33, 0)
const NOW_AFTERNOON = new Date(2026, 11, 27, 14, 0, 0)
const USAGE_START = '我是归序离线助手'
const CLARIFY_START = '需要澄清：'

const tests = []
const test = (name, fn) => { tests.push([name, fn]) }

const msgOf = r => (r && typeof r.message === 'string' ? r.message : '')

test('界面快捷示例不把安排写入标题',()=>expectCreate('新建安排 明天上午9点到10点 项目评审',{
  title:'项目评审',start:'2026-12-28T09:00',end:'2026-12-28T10:00'
}))

function expectIntent(input, expected, now = NOW) {
  assert.deepEqual(parseLocal(input, now), expected, `输入「${input}」`)
}

function expectUsage(input, now = NOW) {
  const r = parseLocal(input, now)
  assert.equal(r.kind, 'help', `输入「${input}」应返回帮助，实际 ${JSON.stringify(r)}`)
  assert.ok(r.message.startsWith(USAGE_START), `输入「${input}」应返回使用说明，实际「${msgOf(r)}」`)
  for (const word of ['新建日程', '查看日程', '搜索文件', '打开页面', '帮助']) {
    assert.ok(r.message.includes(word), `使用说明应提到「${word}」`)
  }
}

function expectClarify(input, pattern, now = NOW) {
  const r = parseLocal(input, now)
  assert.equal(r.kind, 'help', `输入「${input}」应要求澄清（help），实际 ${JSON.stringify(r)}`)
  assert.ok(r.message.startsWith(CLARIFY_START), `输入「${input}」应是澄清而非使用说明，实际「${r.message}」`)
  assert.notEqual(r.kind, 'create', `澄清场景绝不能产生 create：${input}`)
  if (pattern) assert.match(r.message, pattern, `输入「${input}」澄清内容`)
}

function expectCreate(input, expected, now = NOW) {
  const r = parseLocal(input, now)
  assert.deepEqual(r, {kind: 'create', ...expected}, `输入「${input}」`)
  assert.match(r.start, /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/)
  assert.match(r.end, /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/)
}

// ---------- 1. 导出与纯函数基线 ----------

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

// ---------- 2. 打开指定页面 ----------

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

// ---------- 3. 查看日程（只读 agenda） ----------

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

// ---------- 4. 按关键词搜索文件 ----------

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

// ---------- 5. 新建日程：明确完整才 create ----------

test('create：明天下午3点到4点', () => {
  expectCreate('新建日程 明天下午3点到4点 项目评审', {
    title: '项目评审', start: '2026-12-28T15:00', end: '2026-12-28T16:00',
  })
})

test('create：今天稍后的时段可用（相对 now 的未来）', () => {
  expectCreate('新建日程：今天下午4点到5点半 复盘', {
    title: '复盘', start: '2026-12-27T16:00', end: '2026-12-27T17:30',
  })
})

test('create：ISO 日期 + 24 小时时段', () => {
  expectCreate('新增日程 2026-12-28 14:00-15:30 设计评审', {
    title: '设计评审', start: '2026-12-28T14:00', end: '2026-12-28T15:30',
  })
  expectCreate('创建会议：2026-12-28 14:00到15:30 设计评审', {
    title: '设计评审', start: '2026-12-28T14:00', end: '2026-12-28T15:30',
  })
})

test('create：中文数字日期、中文数字时间与“半”', () => {
  expectCreate('安排明天上午九点半到十一点的项目评审', {
    title: '项目评审', start: '2026-12-28T09:30', end: '2026-12-28T11:00',
  })
  expectCreate('新建日程 后天下午三点到四点 客户访谈', {
    title: '客户访谈', start: '2026-12-29T15:00', end: '2026-12-29T16:00',
  })
})

test('create：动词与日期/时间/标题顺序可互换', () => {
  expectCreate('明天下午三点到四点，帮我安排一个日程：项目评审', {
    title: '项目评审', start: '2026-12-28T15:00', end: '2026-12-28T16:00',
  })
  expectCreate('明天下午3点到4点安排项目评审', {
    title: '项目评审', start: '2026-12-28T15:00', end: '2026-12-28T16:00',
  })
  expectCreate('把项目评审安排在明天下午3点到4点', {
    title: '项目评审', start: '2026-12-28T15:00', end: '2026-12-28T16:00',
  })
  expectCreate('把周会安排在后天上午10点到11点', {
    title: '周会', start: '2026-12-29T10:00', end: '2026-12-29T11:00',
  })
})

test('create：多种汉语创建线索（预约/约个/记录一下日程/加个）', () => {
  expectCreate('预约明天下午3点到4点体检', {
    title: '体检', start: '2026-12-28T15:00', end: '2026-12-28T16:00',
  })
  expectCreate('约个明天上午9点到10点的体检', {
    title: '体检', start: '2026-12-28T09:00', end: '2026-12-28T10:00',
  })
  expectCreate('记录一下日程：明天下午3点到4点 取体检报告', {
    title: '取体检报告', start: '2026-12-28T15:00', end: '2026-12-28T16:00',
  })
  expectCreate('加个明天下午3点到4点的项目沟通会', {
    title: '项目沟通会', start: '2026-12-28T15:00', end: '2026-12-28T16:00',
  })
  expectCreate('新建一个会议：明天14:00到15:00 周会', {
    title: '周会', start: '2026-12-28T14:00', end: '2026-12-28T15:00',
  })
})

test('create：标题可从“主题是/标题：/会议：”等标记提取', () => {
  expectCreate('新建会议：明天下午3点到4点，主题是项目评审', {
    title: '项目评审', start: '2026-12-28T15:00', end: '2026-12-28T16:00',
  })
  expectCreate('新建日程：明天下午3点到4点，标题：周会', {
    title: '周会', start: '2026-12-28T15:00', end: '2026-12-28T16:00',
  })
  expectCreate('安排明天下午3点到4点的会议：项目评审', {
    title: '项目评审', start: '2026-12-28T15:00', end: '2026-12-28T16:00',
  })
  expectCreate('新建日程 明天下午2点到3点，评审：第二阶段', {
    title: '评审：第二阶段', start: '2026-12-28T14:00', end: '2026-12-28T15:00',
  })
  expectCreate('新建日程 明天下午3点到4点 评审第3点建议', {
    title: '评审第3点建议', start: '2026-12-28T15:00', end: '2026-12-28T16:00',
  })
})

test('create：时段前缀决定上下午，结束时间继承同一时段', () => {
  expectCreate('新建日程 明天早上8点到9点 晨会', {
    title: '晨会', start: '2026-12-28T08:00', end: '2026-12-28T09:00',
  })
  expectCreate('新建日程 明天上午10点到11点 项目评审', {
    title: '项目评审', start: '2026-12-28T10:00', end: '2026-12-28T11:00',
  })
  expectCreate('新建日程 明天中午1点到2点 午餐沟通', {
    title: '午餐沟通', start: '2026-12-28T13:00', end: '2026-12-28T14:00',
  })
  expectCreate('新建日程 明天下午3点半到4点半 项目评审', {
    title: '项目评审', start: '2026-12-28T15:30', end: '2026-12-28T16:30',
  })
  expectCreate('新建日程 明天下午3点到4:00 项目评审', {
    title: '项目评审', start: '2026-12-28T15:00', end: '2026-12-28T16:00',
  })
  expectCreate('新建日程 明天下午3点一刻到4点三刻 项目评审', {
    title: '项目评审', start: '2026-12-28T15:15', end: '2026-12-28T16:45',
  })
  expectCreate('新建日程 明天下午3:30到4:15 项目评审', {
    title: '项目评审', start: '2026-12-28T15:30', end: '2026-12-28T16:15',
  })
  expectCreate('新建日程 明天傍晚6点到7点 散步', {
    title: '散步', start: '2026-12-28T18:00', end: '2026-12-28T19:00',
  })
})

test('create：24 小时制“点”写法无需上下午前缀', () => {
  expectCreate('新建日程 明天15点到16点 项目评审', {
    title: '项目评审', start: '2026-12-28T15:00', end: '2026-12-28T16:00',
  })
  expectCreate('新建日程 明天下午2点至3点 项目评审', {
    title: '项目评审', start: '2026-12-28T14:00', end: '2026-12-28T15:00',
  })
  expectCreate('新建日程 明天上午10点~11点 项目评审', {
    title: '项目评审', start: '2026-12-28T10:00', end: '2026-12-28T11:00',
  })
  expectCreate('新建日程 明天上午10点—11点 项目评审', {
    title: '项目评审', start: '2026-12-28T10:00', end: '2026-12-28T11:00',
  })
})

test('create：今晚/明晚等词同时给出日期与时段', () => {
  expectCreate('新建日程 明晚8点到9点 家庭聚餐', {
    title: '家庭聚餐', start: '2026-12-28T20:00', end: '2026-12-28T21:00',
  })
  expectCreate('新建日程 今晚8:00到9:00 复盘', {
    title: '复盘', start: '2026-12-27T20:00', end: '2026-12-27T21:00',
  })
  expectCreate('新建日程 明天晚上7点到8点 值班', {
    title: '值班', start: '2026-12-28T19:00', end: '2026-12-28T20:00',
  })
})

test('create：明确跨午夜的晚上到凌晨时段，结束落在次日', () => {
  expectCreate('添加日程：后天晚上7点到凌晨1点 值班', {
    title: '值班', start: '2026-12-29T19:00', end: '2026-12-30T01:00',
  })
  expectCreate('新建日程 明天晚上11点到凌晨1点 设备巡检', {
    title: '设备巡检', start: '2026-12-28T23:00', end: '2026-12-29T01:00',
  })
})

test('create：全角数字与全角冒号可按本地时间解析', () => {
  expectCreate('新建日程 明天下午３点到４点 项目评审', {
    title: '项目评审', start: '2026-12-28T15:00', end: '2026-12-28T16:00',
  })
  expectCreate('新建日程 明天１４：００到１５：３０ 项目评审', {
    title: '项目评审', start: '2026-12-28T14:00', end: '2026-12-28T15:30',
  })
})

test('create：开始时间等于 now 允许，过去则拒绝', () => {
  expectCreate('新建日程 今天下午2点到3点 项目评审', {
    title: '项目评审', start: '2026-12-27T14:00', end: '2026-12-27T15:00',
  }, NOW_AFTERNOON)
  expectClarify('新建日程 今天下午1点到2点 项目评审', /已经过去/, NOW_AFTERNOON)
})

test('create：能帮我…吗 仍是新建命令（标题真实存在时）', () => {
  expectCreate('能帮我新建明天下午3点到4点的项目评审会议吗', {
    title: '项目评审会议', start: '2026-12-28T15:00', end: '2026-12-28T16:00',
  })
  expectCreate('帮我新建日程 明天下午3点到4点 项目评审', {
    title: '项目评审', start: '2026-12-28T15:00', end: '2026-12-28T16:00',
  })
})

// ---------- 6. create 的澄清边界 ----------

test('缺少日期（只有时段/标题）要澄清', () => {
  expectClarify('新建日程 项目评审', /具体日期/)
  expectClarify('新建日程 下午3点到4点 项目评审', /具体日期/)
  expectClarify('新建日程 下周下午3点到4点 项目评审', /具体日期/)
})

test('缺少时间或缺少结束时间要澄清', () => {
  expectClarify('新建日程 明天 项目评审', /开始和结束时间/)
  expectClarify('新建日程 明天下午3点 项目评审', /结束时间/)
})

test('缺少标题或标题只是泛称要澄清', () => {
  expectClarify('新建日程 明天下午3点到4点', /补充日程标题/)
  expectClarify('新建日程 明天下午3点到4点 开会', /补充日程标题/)
  expectClarify('安排明天下午3点到4点的会议', /补充日程标题/)
  expectClarify('能帮我新建明天下午3点到4点的会议吗', /补充日程标题/)
})

test('无效日期要澄清', () => {
  expectClarify('新建日程 2026-02-30 14:00-15:00 项目评审', /日期无效/)
  expectClarify('新建日程 2026-13-01 14:00-15:00 项目评审', /日期无效/)
  expectClarify('新建日程 2027年2月29日 14:00-15:00 项目评审', /日期无效/)
})

test('12 小时制裸“点”不猜上下午，要澄清', () => {
  expectClarify('新建日程 明天3点到4点 项目评审', /时间不够明确/)
  expectClarify('新建日程 明天15点到4点 项目评审', /时间不够明确/)
  expectClarify('新建日程 明天从3点到4点 项目评审', /时间不够明确/)
})

test('无效时间要澄清', () => {
  expectClarify('新建日程 明天下午25点到26点 项目评审', /时间无效/)
  expectClarify('新建日程 明天下午3点60分到4点 项目评审', /时间无效/)
  expectClarify('新建日程 明天晚上10点到12点 项目评审', /时间无效/)
  expectClarify('新建日程 明天下午3点到4点5点 项目评审', /时间无效/)
})

test('结束时间必须晚于开始时间', () => {
  expectClarify('新建日程 明天下午4点到3点 项目评审', /结束时间必须晚于开始时间/)
  expectClarify('新建日程 明天下午3点到3点 项目评审', /结束时间必须晚于开始时间/)
  expectClarify('新建日程 明天下午3点到下午2点 项目评审', /结束时间必须晚于开始时间/)
})

test('起止时间必须用“到/至/-”等明确连接', () => {
  expectClarify('新建日程 明天下午3点，4点 项目评审', /明确写出开始和结束时间/)
  expectClarify('新建日程 明天3点4点 项目评审', /明确写出开始和结束时间|时间/)
})

test('开始时间已过去要澄清（相对现在判断）', () => {
  expectClarify('新建日程 今天凌晨1点到2点 项目评审', /已经过去/)
  expectClarify('新建日程 2026-01-01 09:00-10:00 项目评审', /已经过去/)
  expectClarify('新建日程 本周一上午9点到10点 项目评审', /已经过去/)
})

test('一次多个新建/多个时段要澄清，不拆分不猜测', () => {
  expectClarify('新建日程 明天下午3点到4点 项目评审，新建日程 后天上午9点到10点 复盘', /一次只能新建一个日程/)
  expectClarify('新建日程 明天下午3点到4点 项目评审 后天上午9点到10点 复盘', /一次只能指定一个日期/)
  expectClarify('新建日程 明天下午3点到4点 项目评审，再新建会议 后天14:00-15:00 周会', /一次只能新建一个日程/)
  expectClarify('新建日程 明天下午3点到4点 或下午5点到6点 项目评审', /日期|时间/)
})

test('新建夹带其他动作（打开/搜索/查看）时整体澄清，不误建日程', () => {
  for (const input of [
    '新建日程 明天下午3点到4点 项目评审，然后打开文件',
    '打开文件并新建日程 明天下午3点到4点 项目评审',
    '新建日程 明天下午3点到4点 项目评审，再搜索文件 预算',
    '新建日程 明天下午3点到4点 项目评审，顺便打开日程',
    '搜索文件 预算，并新建明天下午3点到4点的会议',
    '新建日程 明天下午3点到4点 项目评审，再查看明天的日程',
  ]) expectClarify(input, /一次只能执行一个操作/)
})

test('新建后夹带删除/取消/修改/提醒等其他动作时整体澄清，不误建日程', () => {
  for (const input of [
    '新建日程 明天下午3点到4点 项目评审，并删除会议',
    '新建日程 明天下午3点到4点 项目评审，再把周会改到下午5点到6点',
    '新建日程 明天下午3点到4点 项目评审，同时取消周会',
    '新建日程 明天下午3点到4点 项目评审，另外提醒我买咖啡',
    '先取消会议，再新建日程 明天下午3点到4点 项目评审',
  ]) expectClarify(input, /一次只能执行一个操作/)
})

test('泛化写入动词没有明确日程语义时不产生 create，并给出澄清', () => {
  for (const input of [
    '记一下：明天下午3点到4点 取体检报告',
    '添加联系人 明天下午3点到4点 电话沟通',
    '新建项目 明天下午3点到4点 讨论',
    '新建一个标签 明天下午3点到4点 整理资料',
    '加个明天下午3点到4点的闹钟',
    '新建文档 明天下午3点到4点 写方案',
  ]) expectClarify(input, /请明确说明要新建日程/)
  for (const input of ['记一下：明天下午3点到4点 取体检报告', '添加联系人 明天下午3点到4点 电话沟通']) {
    const r = parseLocal(input, NOW)
    assert.notEqual(r.kind, 'create', `输入「${input}」不应被当作日程写入`)
  }
})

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

// ---------- 7. 帮助与未知 ----------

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
    if (r.kind === 'help') assert.ok(r.message.startsWith(CLARIFY_START), `输入「${input}」：${r.message}`)
  }
  expectClarify('查看明天的日程并打开外观设置', /一次只能执行一个操作/)
  expectClarify('搜索文件 预算 然后打开首页', /一次只能执行一个操作/)
  expectClarify('打开日程并打开文件', /一次只能执行一个操作/)
})

// ---------- 运行 ----------

let passed = 0
const failures = []
for (const [name, fn] of tests) {
  try {
    await fn()
    passed++
    console.log(`PASS ${name}`)
  } catch (err) {
    failures.push({name, err})
    console.log(`FAIL ${name}`)
  }
}
if (failures.length > 0) {
  for (const {name, err} of failures) {
    console.error(`\nFAIL ${name}\n${err && err.stack ? err.stack : String(err)}`)
  }
  console.error(`\n${passed}/${tests.length} 条通过，${failures.length} 条失败`)
  process.exitCode = 1
} else {
  console.log(`\n${passed}/${tests.length} 条测试全部通过`)
}
