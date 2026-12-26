// 归序 2.0 · 离线助手本地规则解析
// 纯 TypeScript，无依赖、无副作用、不访问网络/文件/全局状态。
// 只把“明确且完整”的中文新建日程请求识别为 create；其余写入一律不产生。

export type LocalIntent =
  | { kind: 'open'; page: 'schedule' | 'files' | 'home' | 'history' | 'appearance' }
  | { kind: 'agenda'; date: string }
  | { kind: 'search'; keyword: string }
  | { kind: 'create'; title: string; start: string; end: string }
  | { kind: 'help'; message: string }
  | { kind: 'unknown' }

type Page = 'schedule' | 'files' | 'home' | 'history' | 'appearance'

const HELP_MESSAGE =
  '我是归序离线助手，只在本机按规则识别中文命令，不会连接云端。\n' +
  '· 新建日程：如“新建日程 明天下午3点到4点 项目评审”。必须同时说清日期、开始时间、结束时间和标题；只新建一个日程。\n' +
  '· 查看日程：如“今天有什么安排”“查看明天的日程”“下周三的议程”。\n' +
  '· 搜索文件：如“搜索文件 预算”“在文件里找发票”“查找包含合同的文档”。\n' +
  '· 打开页面：日程、文件、首页、历史记录、外观设置，如“打开日程”“回到首页”“打开外观设置”。\n' +
  '· 帮助：如“帮助”“怎么用”。\n' +
  '除新建日程外，我不会执行其他写入、删除或修改操作。'

const CLARIFY = {
  multi: '需要澄清：一次只能执行一个操作，请只保留一个明确的请求。',
  multiCreate: '需要澄清：一次只能新建一个日程，请只说明一个日程。',
  multipleDate: '需要澄清：一次只能指定一个日期，请只保留一个明确的日期。',
  missingDate: '需要澄清：请说明日程的具体日期，例如“明天”或“2026-12-28”。',
  invalidDate: '需要澄清：日期无效，请使用真实存在的日期，例如“2026-12-28”。',
  coarseDate: '需要澄清：请说明具体是哪一天，例如“明天”或“2026-12-28”。',
  missingTime: '需要澄清：请说明开始和结束时间，例如“下午3点到4点”或“14:00-15:00”。',
  missingEnd: '需要澄清：缺少结束时间，请同时说明开始和结束时间，例如“下午3点到4点”。',
  ambiguousTime: '需要澄清：时间不够明确（12小时制请注明上午、下午或晚上，或改用24小时制如 15:00）。',
  invalidTime: '需要澄清：时间无效，请使用有效的开始和结束时间，例如“下午3点到4点”或“14:00-15:00”。',
  noRange: '需要澄清：请用“到”或“-”明确写出开始和结束时间，例如“下午3点到4点”或“14:00-15:00”。',
  endBeforeStart: '需要澄清：结束时间必须晚于开始时间，请重新说明时段。',
  past: '需要澄清：开始时间已经过去，请安排在当前时间之后的日程。',
  missingTitle: '需要澄清：请补充日程标题，例如“新建日程 明天下午3点到4点 项目评审”。',
  notSchedule: '需要澄清：请明确说明要新建日程，例如“新建日程 明天下午3点到4点 项目评审”。',
  unsupportedWrite: '需要澄清：离线助手只能新建日程，不能删除、取消或修改日程，请只保留我可以执行的请求。',
  missingKeyword: '需要澄清：请告诉我要搜索文件的关键词，例如“搜索文件 预算”。',
} as const

function clarify(message: string): LocalIntent {
  return { kind: 'help', message }
}

// ---------- 基础工具 ----------

const CN_DIGIT: Record<string, number> = {
  零: 0, 〇: 0, 一: 1, 二: 2, 两: 2, 三: 3, 四: 4, 五: 5, 六: 6, 七: 7, 八: 8, 九: 9,
}
const CN_CHARS = '零〇一二两三四五六七八九十'

function pad2(n: number): string {
  return String(n).padStart(2, '0')
}

/** 解析阿拉伯数字或 0..59 的中文数字（如 三、十、十二、二十三、零五）。 */
function parseNumberToken(token: string): number | null {
  if (/^\d+$/.test(token)) {
    const n = Number(token)
    return Number.isSafeInteger(n) ? n : null
  }
  if (token.length === 1) return token in CN_DIGIT ? CN_DIGIT[token] : null
  if (token.length === 2 && (token[0] === '零' || token[0] === '〇') && token[1] in CN_DIGIT) {
    return CN_DIGIT[token[1]]
  }
  const ten = token.indexOf('十')
  if (ten === -1) return null
  const left = token.slice(0, ten)
  const right = token.slice(ten + 1)
  if (left.includes('十') || right.includes('十')) return null
  if (left.length > 1 || right.length > 1) return null
  const tens = left === '' ? 1 : CN_DIGIT[left]
  const ones = right === '' ? 0 : CN_DIGIT[right]
  if (tens === undefined || ones === undefined) return null
  return tens * 10 + ones
}

function normalize(input: string): string {
  let s = String(input)
  let out = ''
  for (const ch of s) {
    const code = ch.codePointAt(0) ?? 0
    if (code >= 0xff10 && code <= 0xff19) out += String.fromCharCode(code - 0xff10 + 48)
    else if (code >= 0xff21 && code <= 0xff3a) out += String.fromCharCode(code - 0xff21 + 65)
    else if (code >= 0xff41 && code <= 0xff5a) out += String.fromCharCode(code - 0xff41 + 97)
    else if (code === 0x3000) out += ' '
    else if (code === 0x200b || code === 0x200c || code === 0x200d || code === 0xfeff) out += ''
    else out += ch
  }
  s = out.replace(/[ \t\r\n\f\v]+/g, ' ').trim()
  return s
}

function isValidYmd(y: number, m: number, d: number): boolean {
  if (!Number.isInteger(y) || !Number.isInteger(m) || !Number.isInteger(d)) return false
  if (y < 1900 || y > 9999 || m < 1 || m > 12 || d < 1 || d > 31) return false
  const dt = new Date(y, m - 1, d)
  return dt.getFullYear() === y && dt.getMonth() === m - 1 && dt.getDate() === d
}

function dateOnlyFrom(base: Date, deltaDays: number): { y: number; m: number; d: number } {
  const dt = new Date(base.getFullYear(), base.getMonth(), base.getDate() + deltaDays)
  return { y: dt.getFullYear(), m: dt.getMonth() + 1, d: dt.getDate() }
}

function ymdString(y: number, m: number, d: number): string {
  return `${String(y).padStart(4, '0')}-${pad2(m)}-${pad2(d)}`
}

function dateTimeString(y: number, m: number, d: number, hh: number, mm: number): string {
  return `${ymdString(y, m, d)}T${pad2(hh)}:${pad2(mm)}`
}

// ---------- 日期解析 ----------

interface DateMatch {
  index: number
  end: number
  y: number
  m: number
  d: number
  valid: boolean
  periodHint: string | null
}

const MD_TOKEN = `(?:\\d{1,2}|[${CN_CHARS}]{1,3})`

function scanDates(text: string, now: Date): DateMatch[] {
  const raw: Array<DateMatch & { yearless: boolean }> = []
  const today = dateOnlyFrom(now, 0)
  const todayStart = new Date(today.y, today.m - 1, today.d).getTime()
  const currentYear = today.y

  const push = (index: number, end: number, y: number, m: number, d: number, yearless: boolean, periodHint: string | null = null) => {
    let valid = isValidYmd(y, m, d)
    let fy = y, fm = m, fd = d
    if (yearless) {
      valid = false
      for (let add = 0; add <= 4; add++) {
        const cy = currentYear + add
        if (!isValidYmd(cy, m, d)) continue
        if (new Date(cy, m - 1, d).getTime() < todayStart) continue
        fy = cy; fm = m; fd = d; valid = true
        break
      }
    }
    raw.push({ index, end, y: fy, m: fm, d: fd, valid, periodHint, yearless })
  }

  const collect = (re: RegExp, handler: (m: RegExpExecArray) => void) => {
    re.lastIndex = 0
    let m: RegExpExecArray | null
    while ((m = re.exec(text)) !== null) {
      if (m[0].length === 0) { re.lastIndex++; continue }
      handler(m)
    }
  }

  // 1. 中文数字年份：二〇二六年十二月二十八日
  collect(new RegExp(`(?<!\\d)([零〇一二三四五六七八九]{4})\\s*年\\s*(${MD_TOKEN})\\s*月\\s*(${MD_TOKEN})\\s*[日号]?`, 'g'), m => {
    const y = Number(m[1].replace(/〇/g, '零').split('').map(c => CN_DIGIT[c]).join(''))
    const mo = parseNumberToken(m[2]); const da = parseNumberToken(m[3])
    if (mo === null || da === null) { push(m.index, m.index + m[0].length, NaN, NaN, NaN, false); return }
    push(m.index, m.index + m[0].length, y, mo, da, false)
  })
  // 2. 2026年12月28日
  collect(new RegExp(`(?<!\\d)(\\d{4})\\s*年\\s*(${MD_TOKEN})\\s*月\\s*(${MD_TOKEN})\\s*[日号]?`, 'g'), m => {
    const mo = parseNumberToken(m[2]); const da = parseNumberToken(m[3])
    if (mo === null || da === null) { push(m.index, m.index + m[0].length, NaN, NaN, NaN, false); return }
    push(m.index, m.index + m[0].length, Number(m[1]), mo, da, false)
  })
  // 3. 2026-12-28 / 2026/12/28 / 2026.12.28
  collect(/(?<!\d)(\d{4})([-/.])(\d{1,2})\2(\d{1,2})(?!\d)/g, m => {
    const mo = Number(m[3]); const da = Number(m[4])
    push(m.index, m.index + m[0].length, Number(m[1]), mo, da, false)
  })
  // 4. 12月28日 / 十二月二十八号
  collect(new RegExp(`(?<!\\d)(${MD_TOKEN})\\s*月\\s*(${MD_TOKEN})\\s*[日号]?`, 'g'), m => {
    const mo = parseNumberToken(m[1]); const da = parseNumberToken(m[2])
    if (mo === null || da === null) { push(m.index, m.index + m[0].length, NaN, NaN, NaN, true); return }
    push(m.index, m.index + m[0].length, currentYear, mo, da, true)
  })
  // 5. 12/28
  collect(/(?<![\d/])(\d{1,2})\/(\d{1,2})(?![\d/])/g, m => {
    push(m.index, m.index + m[0].length, currentYear, Number(m[1]), Number(m[2]), true)
  })
  // 6. 相对日期
  const RELATIVE: Record<string, { offset: number; period: string | null }> = {
    今天: { offset: 0, period: null }, 今日: { offset: 0, period: null }, 今儿: { offset: 0, period: null },
    明天: { offset: 1, period: null }, 明日: { offset: 1, period: null }, 明儿: { offset: 1, period: null },
    后天: { offset: 2, period: null }, 大后天: { offset: 3, period: null },
    今晚: { offset: 0, period: '晚上' }, 明晚: { offset: 1, period: '晚上' },
    今早: { offset: 0, period: '早上' }, 明早: { offset: 1, period: '早上' },
    今晨: { offset: 0, period: '清晨' }, 明晨: { offset: 1, period: '清晨' },
  }
  collect(/(大后天|(?<!明)后天|明天|明日|明儿|今天|今日|今儿|今晚|明晚|明早|今早|今晨|明晨)/g, m => {
    const info = RELATIVE[m[1]]
    if (!info) return
    const dd = dateOnlyFrom(now, info.offset)
    push(m.index, m.index + m[0].length, dd.y, dd.m, dd.d, false, info.period)
  })
  // 7. 本周三 / 下星期三 / 这礼拜天 / 周三（最近将至的一天，今天命中则为今天）
  collect(/(?<![每隔下上这])(?:(?:本周|这周|下周|上周)\s*(?:周|星期|礼拜)?|(?:本|这个|这|下个|下|上个|上)\s*(?:周|星期|礼拜)|(?:周|星期|礼拜))\s*([一二三四五六日天1-7])/g, m => {
    const dayTok = m[1]
    if (!/^[一二三四五六日天1-7]$/.test(dayTok)) return
    const qualifier = m[0].slice(0, m[0].length - dayTok.length).trim()
    const target = dayTok === '日' || dayTok === '天' || dayTok === '7' ? 6 : '一二三四五六'.indexOf(dayTok)
    if (target < 0) return
    const cur = (now.getDay() + 6) % 7 // 周一=0 ... 周日=6
    let delta: number
    if (qualifier.startsWith('下')) delta = 7 - cur + target
    else if (qualifier.startsWith('上')) delta = -7 - cur + target
    else if (qualifier === '周' || qualifier === '星期' || qualifier === '礼拜') delta = (target - cur + 7) % 7
    else if (qualifier !== '') delta = target - cur
    else delta = (target - cur + 7) % 7
    const dd = dateOnlyFrom(now, delta)
    push(m.index, m.index + m[0].length, dd.y, dd.m, dd.d, false)
  })

  raw.sort((a, b) => a.index - b.index || (b.end - b.index) - (a.end - a.index))
  const out: DateMatch[] = []
  let lastEnd = -1
  for (const item of raw) {
    if (item.index < lastEnd) continue
    out.push({ index: item.index, end: item.end, y: item.y, m: item.m, d: item.d, valid: item.valid, periodHint: item.periodHint })
    lastEnd = item.end
  }
  return out
}

const COARSE_DATE = /(?:明后天|这周|本周|下周|上周|这个星期|这星期|下星期|下个星期|上星期|上星期|下个月|下月|这个月|本月|上个月|上月|周末|这周末|本周末|下周末|上周末|年底|年初|月初|月中|月底|年末|明年|今年|去年|最近|近期|过几天|过两天|改天|哪天|每周|每星期|每礼拜|每天|每日|每个月|每月|每年|每个|\d{1,2}\s*月份?|\d{4}\s*年)/

// ---------- 时间解析 ----------

interface ParsedClock {
  index: number
  end: number
  period: string | null
  hour: number
  minute: number
  format: 'colon' | 'dian'
  ok: boolean
}

const CLOCK_SRC =
  `(?:(凌晨|清晨|早上|早晨|上午|中午|午后|下午|傍晚|晚上|夜里|夜间)\\s*)?(?<!第)(\\d{1,4}|[${CN_CHARS}]{1,3})\\s*` +
  `(?:([:：])\\s*(\\d{1,2})(?!\\d)|[点时](?:\\s*(?:(半)|(一刻)|(三刻)|(整)|((?:\\d{1,3}|[${CN_CHARS}]{1,3})\\s*分))|((?:\\d{1,3}|[${CN_CHARS}]{1,3}))(?!\\s*[点时]))?)`

function findClocks(text: string): ParsedClock[] {
  const re = new RegExp(CLOCK_SRC, 'g')
  const out: ParsedClock[] = []
  let m: RegExpExecArray | null
  while ((m = re.exec(text)) !== null) {
    if (m[0].length === 0) { re.lastIndex++; continue }
    const period = m[1] ?? null
    const hour = parseNumberToken(m[2])
    let minute: number | null
    let format: 'colon' | 'dian'
    if (m[3] !== undefined) {
      format = 'colon'
      minute = Number(m[4])
    } else {
      format = 'dian'
      if (m[5] === '半') minute = 30
      else if (m[6] === '一刻') minute = 15
      else if (m[7] === '三刻') minute = 45
      else if (m[8] === '整') minute = 0
      else if (m[9] !== undefined) minute = parseNumberToken(m[9].replace(/[\s分]/g, ''))
      else if (m[10] !== undefined) minute = parseNumberToken(m[10])
      else minute = 0
    }
    const ok = hour !== null && minute !== null && hour >= 0 && hour <= 23 && minute >= 0 && minute <= 59
    out.push({ index: m.index, end: m.index + m[0].length, period, hour: hour ?? -1, minute: minute ?? -1, format, ok })
  }
  return out
}

type ClockResolution =
  | { ok: true; hour: number; minute: number }
  | { ok: false; reason: 'ambiguous' | 'invalid' }

function resolveClock(periodRaw: string | null, hour: number, minute: number, format: 'colon' | 'dian'): ClockResolution {
  if (!Number.isInteger(hour) || !Number.isInteger(minute) || hour < 0 || hour > 23 || minute < 0 || minute > 59) {
    return { ok: false, reason: 'invalid' }
  }
  if (periodRaw === null) {
    if (format === 'colon') return { ok: true, hour, minute }
    if (hour === 0 || (hour >= 13 && hour <= 23)) return { ok: true, hour, minute }
    if (hour >= 1 && hour <= 12) return { ok: false, reason: 'ambiguous' }
    return { ok: false, reason: 'invalid' }
  }
  let period = periodRaw
  if (period === '午后') period = '下午'
  if (period === '夜里' || period === '夜间') period = '晚上'
  switch (period) {
    case '凌晨':
      if (hour >= 0 && hour <= 6) return { ok: true, hour, minute }
      if (hour === 12) return { ok: true, hour: 0, minute }
      return { ok: false, reason: 'invalid' }
    case '清晨':
      if (hour >= 5 && hour <= 8) return { ok: true, hour, minute }
      return { ok: false, reason: 'invalid' }
    case '早上':
    case '早晨':
      if (hour >= 5 && hour <= 11) return { ok: true, hour, minute }
      return { ok: false, reason: 'invalid' }
    case '上午':
      if (hour >= 0 && hour <= 11) return { ok: true, hour, minute }
      return { ok: false, reason: 'invalid' }
    case '中午':
      if (hour === 11 || hour === 12) return { ok: true, hour, minute }
      if (hour >= 1 && hour <= 3) return { ok: true, hour: hour + 12, minute }
      return { ok: false, reason: 'invalid' }
    case '下午':
      if (hour === 12) return { ok: true, hour: 12, minute }
      if (hour >= 1 && hour <= 11) return { ok: true, hour: hour + 12, minute }
      if (hour >= 13 && hour <= 23) return { ok: true, hour, minute }
      return { ok: false, reason: 'invalid' }
    case '傍晚':
      if (hour >= 5 && hour <= 7) return { ok: true, hour: hour + 12, minute }
      if (hour >= 17 && hour <= 19) return { ok: true, hour, minute }
      return { ok: false, reason: 'invalid' }
    case '晚上':
      if (hour >= 6 && hour <= 11) return { ok: true, hour: hour + 12, minute }
      if (hour >= 18 && hour <= 23) return { ok: true, hour, minute }
      return { ok: false, reason: 'invalid' }
    default:
      return { ok: false, reason: 'invalid' }
  }
}

const RANGE_SEPARATOR = /^(?:到|至|~|～|-|—|–|－|―|−)$/
const NEXT_DAY_PERIODS = new Set(['凌晨', '清晨', '早上', '早晨'])

// ---------- 多动作信号 ----------

const PAGE_TARGET =
  '(?:外观设置|外观页面|外观页|外观界面|外观|主题设置|主题|界面设置|皮肤设置|皮肤|样式设置|' +
  '历史记录页面|历史记录|历史页面|历史页|历史界面|浏览历史|操作历史|历史|' +
  '首页面|主页面|首页|主页|起始页|初始页|主界面|主页面|' +
  '文件管理页面|文件管理|文件列表|文件页面|文件页|文件|文档页面|文档页|文档|' +
  '日程管理页面|日程管理|日程页面|日程页|日程界面|日程表|日程|日历页面|日历页|日历)'

const LOOSE_OPEN_RE = new RegExp(
  `(?:打开|进入|切到|切换到|跳转到|跳到|转到|前往|回到|返回|回|去)\\s*(?:一下)?\\s*(?:我的)?\\s*${PAGE_TARGET}`, 'g')

const VERB_SRC = '(?:搜索|搜一搜|搜一下|搜|检索|查找一下|查找|查一下|查一查|查查|查询|找一下|找一找|找找|找)'

const LOOSE_SEARCH_RE = new RegExp(
  `${VERB_SRC}[^，,。.!！?？;；]{0,16}?(?:文件|文档)` +
  '|(?:文件|文档)(?:搜索|查找|检索|查询)' +
  '|在\\s*(?:我的|本地|所有|全部)?\\s*(?:文件|文档)(?:夹)?\\s*(?:里|中|内|里面|当中|中间)\\s*' + VERB_SRC +
  '|关键词\\s*(?:搜索|搜|查找|找|检索|查询)?\\s*(?:文件|文档)', 'g')

const LOOSE_AGENDA_RE =
  /(?:查看|查一下|查询|查查|看看|看一下|列出|显示|有什么|有啥|有哪些|是什么|哪些)[^，,。.!！?？;；]{0,16}?(?:日程|议程|待办事项|待办|行程|安排|会议|计划|活动|日历)/

// 逗号/分句连接词之后又出现其他动作（删除、取消、修改、打开、搜索等），说明是复合请求。
const OTHER_ACTION_TAIL_RE =
  /(?:[，,；;。]|并且|然后|接着|同时|顺便|另外|还要|以及|再|并)\s*(?:帮我|请|帮忙)?\s*(?:把|将)?[^，,。；;！？!?]{0,8}?(?:删除|删掉|取消|修改|更改|改到|改成|调整|移到|推迟|提醒|设置|发送|分享|关闭|打开|进入|搜索|查找|查看|播放|预订|新建|创建|添加|记录|记下|安排|预约|确认|通知|联系)/

const ACTION_WORD_RE = /(?:删除|删掉|取消|修改|更改|改到|改成|调整|移到|推迟|提醒|设置|发送|分享|关闭|打开|进入|搜索|查找|查看|播放|预订|新建|创建|添加|记录|记下|安排|预约|确认|通知|联系)/

// 祈使性的删除/取消/修改（排除“取消吗”“是否取消”这类只读询问）。
const DESTRUCTIVE_RE = /(?<!是否|要不要|会不会|有没有)(?:删除|删掉|取消|修改|更改|改到|改成|调整|移到|推迟|重置|清空)(?!了吗|吗|么|了没|没有|呢)/

/** 主创建线索之外是否还夹带其他动作：线索之前的动作词，或线索之后的分句动作。 */
function hasOtherAction(text: string, cue: { index: number; end: number }): boolean {
  if (ACTION_WORD_RE.test(text.slice(0, cue.index))) return true
  const masked = text.slice(0, cue.index) + ' '.repeat(cue.end - cue.index) + text.slice(cue.end)
  return OTHER_ACTION_TAIL_RE.test(masked)
}

function countMatches(re: RegExp, text: string): number {
  re.lastIndex = 0
  let count = 0
  while (re.exec(text) !== null) {
    count++
    if (re.lastIndex === 0) re.lastIndex++
  }
  return count
}

function looseOpenCount(text: string): number { return countMatches(LOOSE_OPEN_RE, text) }
function looseSearchCount(text: string): number { return countMatches(LOOSE_SEARCH_RE, text) }
function looseAgenda(text: string): boolean { return LOOSE_AGENDA_RE.test(text) }

// ---------- 打开页面 ----------

const OPEN_PREFIX = '(?:请|麻烦|劳驾|帮我|帮助我|帮帮我|帮忙|给我|我想要|我想|我要|能不能帮我|可以帮我|能否帮我|能帮我|可以|能不能|能否)*'
const OPEN_VERB = '(?:打开|进入|切到|切换到|跳转到|跳到|转到|前往|回到|返回|回|去|查看|看看|看一下|显示)'
const OPEN_RE = new RegExp(
  `^\\s*${OPEN_PREFIX}\\s*(?:帮我|给我)?\\s*${OPEN_VERB}\\s*(?:一下)?\\s*(?:我的)?\\s*(${PAGE_TARGET})\\s*(?:页面|页|界面)?\\s*(?:吧|啊|呀|哦|谢谢|一下)?\\s*[。.!！~～？?]*$`)

function matchOpen(text: string): Page | null {
  const m = OPEN_RE.exec(text)
  if (!m) return null
  const target = m[1]
  if (/日程|日历/.test(target)) return 'schedule'
  if (/文件|文档/.test(target)) return 'files'
  if (/首页|主页|起始页|初始页|主界面/.test(target)) return 'home'
  if (/历史/.test(target)) return 'history'
  if (/外观|主题|皮肤|样式|界面设置/.test(target)) return 'appearance'
  return null
}

// ---------- 文件搜索 ----------

const SEARCH_PREFIX = '(?:请|麻烦|劳驾|帮我|帮助我|帮帮我|帮忙|给我|我想要|我想|我要|可以|能不能|能否)*'

function cleanRawKeyword(raw: string): string {
  let k = raw.trim()
  const edge = /^[\s，,。.、；;:：！!？?~～"'“”‘’「」『』《》【】]+|[\s，,。.、；;:：！!？?~～"'“”‘’「」『』《》【】]+$/g
  k = k.replace(edge, '')
  k = k.replace(/^(?:关键词)\s*(?:是|为|[:：])?\s*/, '')
  k = k.replace(/^的\s*/, '')
  k = k.replace(/(?:吧|呢|啊|呀|哦|啦|谢谢|谢谢你)+$/, '').trim()
  k = k.replace(edge, '')
  return k
}

function cleanBeforeFileKeyword(rawBefore: string): string {
  const hadDe = /的\s*$/.test(rawBefore)
  let k = rawBefore.trim()
  const edge = /^[\s，,。.、；;:：！!？?~～"'“”‘’「」『』《》【】]+|[\s，,。.、；;:：！!？?~～"'“”‘’「」『』《》【】]+$/g
  k = k.replace(edge, '')
  k = k.replace(/^(?:我的|本地|所有|全部)?\s*(?:关键词)\s*(?:是|为|[:：])?\s*/, '')
  if (hadDe) k = k.replace(/\s*的\s*$/, '')
  let prev = ''
  const multi = /^(?:包含|含有|包括|关于|有关|内容包含|内容含有|内容是|内容为|内容有|内容|标题包含|标题含有|标题为|标题是|标题有|标题|名字叫做|名字叫|名字是|名称为|名为|文件名包含|文件名含有|文件名为|文件名是|文件名|关键词为|关键词是|关键词)/
  while (prev !== k) {
    prev = k
    k = k.replace(multi, '').trim()
    if (hadDe) k = k.replace(/^(?:带|叫|是|为|有|写着|写)\s*/, '').trim()
  }
  prev = ''
  while (prev !== k) {
    prev = k
    k = k.replace(/\s*(?:相关的|有关的|相关|有关|的)\s*$/, '').trim()
  }
  k = k.replace(edge, '')
  k = k.replace(/(?:吧|呢|啊|呀|哦|啦|谢谢|谢谢你)+$/, '').trim()
  return k
}

function matchSearch(text: string): { keyword: string } | null {
  // 1. 搜索文件里的预算 / 搜索文件 预算 / 搜文件：预算
  // 文件后必须有明确分隔（里/中/内、冒号/逗号/空白、内层搜索动词），避免把“搜索文件名包含…”误当关键词。
  const head = new RegExp(
    `^${SEARCH_PREFIX}\\s*${VERB_SRC}(?:一下)?\\s*(?:在)?\\s*(?:我的|本地|所有|全部)?\\s*(?:文件|文档)(?:夹)?`
  ).exec(text)
  if (head) {
    let rest = text.slice(head[0].length)
    let ok = false
    if (rest === '') ok = true
    else if (/^(?:里面|当中|中间|里|中|内)/.test(rest)) {
      rest = rest.replace(/^(?:里面|当中|中间|里|中|内)\s*/, '')
      rest = rest.replace(new RegExp(`^(?:${VERB_SRC})(?:一下)?\\s*`), '')
      ok = true
    } else if (/^(?:关键词|[:：]|[，,])/.test(rest)) {
      rest = rest.replace(/^(?:关键词\s*)?(?:[:：]|[，,])?\s*/, '')
      ok = true
    } else {
      const directVerb = new RegExp(`^(?:${VERB_SRC})(?:一下)?\\s*`).exec(rest)
      if (directVerb) { rest = rest.slice(directVerb[0].length); ok = true }
      else if (/^\s/.test(rest)) {
        rest = rest.replace(/^\s+/, '')
        rest = rest.replace(new RegExp(`^(?:${VERB_SRC})(?:一下)?\\s*`), '')
        ok = true
      }
    }
    if (ok) return { keyword: cleanRawKeyword(rest) }
  }
  let m: RegExpExecArray | null

  // 2. 在文件里搜索预算
  m = new RegExp(
    `^${SEARCH_PREFIX}\\s*在\\s*(?:我的|本地|所有|全部)?\\s*(?:文件|文档)(?:夹)?\\s*(?:里|中|内|里面|当中|中间)\\s*${VERB_SRC}(?:一下)?\\s*(?:关键词)?\\s*:?\\s*(.*)$`
  ).exec(text)
  if (m) return { keyword: cleanRawKeyword(m[1]) }

  // 3. 文件搜索 预算
  m = new RegExp(
    `^${SEARCH_PREFIX}\\s*(?:文件|文档)(?:搜索|查找|检索|查询)\\s*[:：]?\\s*(.*)$`
  ).exec(text)
  if (m) return { keyword: cleanRawKeyword(m[1]) }

  // 4. 按关键词搜文件 合同
  m = new RegExp(
    `^${SEARCH_PREFIX}\\s*(?:按|用|以)?\\s*关键词\\s*(?:搜索|搜|查找|找|检索|查询)?\\s*(?:文件|文档)?\\s*[:：]?\\s*(.*)$`
  ).exec(text)
  if (m) return { keyword: cleanRawKeyword(m[1]) }

  // 5. 搜索包含预算的文件 / 找一下关于合同的文档 / 搜索预算文件
  m = new RegExp(
    `^${SEARCH_PREFIX}\\s*${VERB_SRC}(?:一下)?\\s*(.+?)\\s*(?:文件|文档)(?:夹)?\\s*(?:吧|呢|啊|呀|谢谢|一下)?\\s*[。.!！~～?？]*$`
  ).exec(text)
  if (m) return { keyword: cleanBeforeFileKeyword(m[1]) }

  return null
}

// ---------- 新建日程意图线索 ----------

const SCHEDULE_NOUN = '会议室|会议日程|会议|日程安排|日程|安排|待办事项|待办|行程|事件|提醒|活动|约会|会'
const QUANT = '一个|一条|一场|一次|个|条|场|下|一下|次'
const CUE_SRC = [
  `(?:新建|创建|新增|添加|记录一下|记录下|记一下|记下)(?:(?:${QUANT})(?:${SCHEDULE_NOUN})?|(?:${SCHEDULE_NOUN}))?`,
  `(?:安排|预约)(?:(?:${QUANT})(?:${SCHEDULE_NOUN})?|(?:${SCHEDULE_NOUN})|(?:到|在|于))?`,
  `(?:加|记|建|约|订|定|排)(?:(?:${QUANT})(?:${SCHEDULE_NOUN})?|(?:${SCHEDULE_NOUN}))`,
].join('|')

const CUE_RE = new RegExp(CUE_SRC, 'g')

function findCreateCues(text: string): Array<{ index: number; end: number; text: string }> {
  const out: Array<{ index: number; end: number; text: string }> = []
  CUE_RE.lastIndex = 0
  let m: RegExpExecArray | null
  while ((m = CUE_RE.exec(text)) !== null) {
    if (m[0].length === 0) { CUE_RE.lastIndex++; continue }
    const matched = m[0]
    const before = m.index > 0 ? text[m.index - 1] : ''
    const after = text[m.index + matched.length] ?? ''
    if (matched === '安排' || matched === '预约') {
      const prevPolite = before === '' || /[\s，,。.：:；;！!？?、]/.test(before) || '请帮我忙烦给要想能可以是来快就先那好行再问'.includes(before)
      const prevTimeOrDate = '点分午晚早晨天日号周一二三四五六日十年月0123456789'.includes(before) && before !== ''
      const afterNounLike = after === '' || /^[\s，,。.：:；;！!？?、的是有了吗呢吧啊嘛表方在如下见为]/.test(after)
      if (!prevPolite && !prevTimeOrDate) continue
      if (afterNounLike) continue
      if (matched === '安排' && /^(?:机制|流程|规则)/.test(after)) continue
      if (matched === '预约' && /^(?:记录|列表|历史|详情|信息|情况|人数|时间|单)/.test(after)) continue
    }
    out.push({ index: m.index, end: m.index + matched.length, text: matched })
  }
  return out
}

const NON_TITLE = new Set([
  '', '会议', '日程', '日程安排', '会议日程', '安排', '待办', '待办事项', '事项', '事件', '提醒', '活动', '约会', '会',
  '开会', '一个会议', '一个日程', '一个会', '会议室', '会议安排', '工作安排', '行程',
])

function cleanTitle(rawChars: string[]): string {
  let t = rawChars.join('')
  const edge = /^[\s，,。.、；;:：！!？?~～\-—–_]+|[\s，,。.、；;:：！!？?~～\-—–_]+$/g
  let prev = ''
  for (let i = 0; i < 8; i++) {
    prev = t
    t = t.replace(edge, '')
    t = t.replace(/^(?:请|麻烦|劳驾|帮我|帮助我|帮帮我|帮忙|给我|我想要|我想|我要|能不能帮我|可以帮我|能否帮我|能帮我|可以|能不能|能否)+/, '').trim()
    t = t.replace(/^(?:的|把|将)\s*/, '').trim()
    if (t === prev) break
  }
  t = t.replace(/^(?:标题|主题|名称|名字|事项|内容|备注)\s*(?:是|为|叫|叫做|[:：])\s*/, '').trim()
  t = t.replace(new RegExp(`^(?:${SCHEDULE_NOUN})\\s*[:：]\\s*`), '').trim()
  t = t.replace(/^(?:的|把|将)\s*/, '').trim()
  t = t.replace(/^["“”'‘’「」『』]+|["“”'‘’「」『』]+$/g, '').trim()
  t = t.replace(/^(?:的)\s*/, '').trim()
  t = t.replace(edge, '')
  t = t.replace(/(?:吧|呢|啊|呀|哦|啦|吗|嘛|谢谢|谢谢你)+$/, '').trim()
  t = t.replace(/\s+/g, ' ')
  return t
}

// ---------- 显式帮助 ----------

function isHelpQuestion(text: string): boolean {
  const t = text.trim()
  if (/^(?:请)?(?:帮助|帮助我|帮帮我|help|使用说明|使用帮助|说明书|说明|用法|怎么用|怎么使用|如何使用|操作说明|命令|命令列表|功能列表|功能|你能做什么|你能干什么|你会什么|你会做什么|你可以做什么|能做什么|能帮我做什么|可以做什么|有什么功能|有哪些功能|有什么命令|有哪些命令|支持什么|支持哪些功能|支持哪些命令|你能帮我什么|你可以帮我什么|你能帮我做什么|你可以帮我做什么|怎么玩|咋用|咋使用|有什么命令可以用)[\s!！。.？?~～]*$/i.test(t)) return true
  if (/^(?:怎么|如何|怎样|咋|咋样)(?:才能|可以|能|去|来)?\s*(?:新建|创建|新增|添加|安排|预约|记录|搜索|搜|查找|找|打开|进入|查看|查|看|使用|用|切换|回到|返回|操作|设置)/.test(t)) return true
  if (/(?:新建|创建|新增|添加|安排|预约|搜索|查找|打开|进入|使用|查看)(?:日程|会议|文件|页面|外观|历史)?[^，,。.!！?？]{0,8}?(?:怎么弄|怎么用|怎么操作|如何使用|如何用|怎么使用|咋用|怎么建|怎么创建|怎么搜索|怎么查|怎么找|怎么打开|怎么添加|怎么新建)/.test(t)) return true
  if (/^(?:你|您)?(?:能|可以|会不会|支持)(?:不能|不可以)?(?:帮我|帮忙)?(?:新建|创建|新增|添加|安排|预约|搜索|搜|查找|找|打开|进入|查看|查|切换|回到|返回)(?:日程|会议|文件|页面|外观|历史)?(?:吗|么|嘛|不)[？?。.!！]*$/.test(t)) return true
  return false
}

// ---------- 主入口 ----------

export function parseLocal(input: string, now: Date = new Date()): LocalIntent {
  const text = normalize(input)
  if (!text) return { kind: 'unknown' }

  // 1. 明确的帮助/用法提问优先，避免被当成新建或打开命令。
  if (isHelpQuestion(text)) return { kind: 'help', message: HELP_MESSAGE }

  // 2. 新建日程：只有同时具备创建线索、唯一有效日期、明确起止时间、非空标题且无其他动作时才输出 create。
  const cues = findCreateCues(text)
  if (cues.length > 0) {
    if (cues.length > 1) return clarify(CLARIFY.multiCreate)
    if (looseOpenCount(text) > 0 || looseSearchCount(text) > 0 || looseAgenda(text)) return clarify(CLARIFY.multi)
    if (hasOtherAction(text, cues[0])) return clarify(CLARIFY.multi)

    const dates = scanDates(text, now)
    if (dates.length > 1) return clarify(CLARIFY.multipleDate)
    if (dates.length === 0) return clarify(CLARIFY.missingDate)
    const dm = dates[0]
    if (!dm.valid) return clarify(CLARIFY.invalidDate)

    // 日期文字用空格抹掉（保持下标），再找时间与标题。
    const chars = text.split('')
    for (let i = dm.index; i < dm.end; i++) chars[i] = ' '
    const withoutDate = chars.join('')
    const clocks = findClocks(withoutDate)
    if (clocks.length === 0) return clarify(CLARIFY.missingTime)
    if (clocks.length === 1) return clarify(CLARIFY.missingEnd)
    if (clocks.length > 2) return clarify(CLARIFY.invalidTime)
    const rangeGap = withoutDate.slice(clocks[0].end, clocks[1].index).trim()
    if (!RANGE_SEPARATOR.test(rangeGap)) return clarify(CLARIFY.noRange)
    if (!clocks[0].ok || !clocks[1].ok) return clarify(CLARIFY.invalidTime)

    const c0 = clocks[0]
    const c1 = clocks[1]
    const contextPeriod = dm.periodHint
    const startPeriodRaw = c0.period ?? contextPeriod
    const startRes = resolveClock(startPeriodRaw, c0.hour, c0.minute, c0.format)
    if (!startRes.ok) return clarify(startRes.reason === 'ambiguous' ? CLARIFY.ambiguousTime : CLARIFY.invalidTime)
    const endPeriodRaw = c1.period ?? startPeriodRaw
    const endRes = resolveClock(endPeriodRaw, c1.hour, c1.minute, c1.format)
    if (!endRes.ok) return clarify(endRes.reason === 'ambiguous' ? CLARIFY.ambiguousTime : CLARIFY.invalidTime)

    const startMins = startRes.hour * 60 + startRes.minute
    const endMins = endRes.hour * 60 + endRes.minute
    let endDayOffset = 0
    if (endMins <= startMins) {
      const endOwnPeriod = c1.period
      if (endOwnPeriod !== null && NEXT_DAY_PERIODS.has(endOwnPeriod) && startRes.hour >= 12) {
        endDayOffset = 1
      } else {
        return clarify(CLARIFY.endBeforeStart)
      }
    }

    // 构造本地时间并核对（例如夏令时跳过的时刻视为无效）。
    const sd = new Date(dm.y, dm.m - 1, dm.d, startRes.hour, startRes.minute, 0, 0)
    const ed = new Date(dm.y, dm.m - 1, dm.d + endDayOffset, endRes.hour, endRes.minute, 0, 0)
    if (sd.getFullYear() !== dm.y || sd.getMonth() !== dm.m - 1 || sd.getDate() !== dm.d ||
      sd.getHours() !== startRes.hour || sd.getMinutes() !== startRes.minute ||
      ed.getHours() !== endRes.hour || ed.getMinutes() !== endRes.minute) {
      return clarify(CLARIFY.invalidTime)
    }
    if (sd.getTime() < now.getTime()) return clarify(CLARIFY.past)

    // 抹掉时间及其连接符，再抹掉创建线索，剩余即候选标题。
    for (let i = c0.index; i < c1.end; i++) chars[i] = ' '
    const cue = cues[0]
    for (let i = cue.index; i < cue.end; i++) chars[i] = ' '
    const title = cleanTitle(chars)
    if (NON_TITLE.has(title)) return clarify(CLARIFY.missingTitle)

    // 只有明确的日程新建意图才可写入：创建线索里要带日程类名词、是安排/预约类动词，
    // 或标题明显是日程/活动。泛化的“添加联系人”“新建项目”“记一下”等不产生 create。
    const cueText = cue.text
    const cueHasScheduleNoun = /(?:日程|会议|待办|行程|事件|提醒|活动|约会|会)/.test(cueText)
    const cueIsSchedulingVerb = /^(?:安排|预约|约|订|定|排)/.test(cueText)
    const titleLooksLikeSchedule = /(?:会议|例会|周会|月会|晨会|年会|晚会|站会|复盘|评审|面试|培训|体检|就诊|复诊|门诊|值班|出差|拜访|答辩|约会|聚餐|活动|行程|讲座|沙龙|路演|巡检|汇报|分享会|讨论会|沟通会|座谈会|访谈|宣讲|考试|课程|典礼|比赛|演出|团建|婚礼|聚会|运动会|家长会|会)$/.test(title)
    if (!cueHasScheduleNoun && !cueIsSchedulingVerb && !titleLooksLikeSchedule) return clarify(CLARIFY.notSchedule)

    return {
      kind: 'create',
      title,
      start: dateTimeString(sd.getFullYear(), sd.getMonth() + 1, sd.getDate(), sd.getHours(), sd.getMinutes()),
      end: dateTimeString(ed.getFullYear(), ed.getMonth() + 1, ed.getDate(), ed.getHours(), ed.getMinutes()),
    }
  }

  // 3. 非写入意图
  const openPage = matchOpen(text)
  const search = matchSearch(text)
  const dates = scanDates(text, now)
  const agendaNoun = /(?:日程|议程|待办事项|待办|行程|安排|会议|计划|活动|日历)/.test(text)
  const agendaMatched = agendaNoun && (dates.length > 0 || COARSE_DATE.test(text))

  const kinds = (openPage !== null ? 1 : 0) + (search !== null ? 1 : 0) + (agendaMatched ? 1 : 0)
  if (kinds > 1) return clarify(CLARIFY.multi)
  if (openPage !== null) return { kind: 'open', page: openPage }

  if (search !== null) {
    if (looseOpenCount(text) > 0 || looseSearchCount(text) > 1 || (agendaNoun && dates.length > 0 && looseAgenda(text))) {
      return clarify(CLARIFY.multi)
    }
    if (!search.keyword) return clarify(CLARIFY.missingKeyword)
    return { kind: 'search', keyword: search.keyword }
  }

  if (agendaMatched) {
    if (looseOpenCount(text) > 0 || looseSearchCount(text) > 0) return clarify(CLARIFY.multi)
    if (DESTRUCTIVE_RE.test(text)) return clarify(CLARIFY.unsupportedWrite)
    if (dates.length > 1) return clarify(CLARIFY.multipleDate)
    if (dates.length === 0) return clarify(CLARIFY.coarseDate)
    const dm = dates[0]
    if (!dm.valid) return clarify(CLARIFY.invalidDate)
    return { kind: 'agenda', date: ymdString(dm.y, dm.m, dm.d) }
  }

  // 没有单个完整意图时，若出现两个以上动作信号，明确澄清而不是猜测执行。
  const looseKinds = (looseOpenCount(text) > 0 ? 1 : 0) + (looseSearchCount(text) > 0 ? 1 : 0) + (looseAgenda(text) ? 1 : 0)
  if (looseKinds > 1 || looseOpenCount(text) > 1 || looseSearchCount(text) > 1) return clarify(CLARIFY.multi)

  return { kind: 'unknown' }
}
