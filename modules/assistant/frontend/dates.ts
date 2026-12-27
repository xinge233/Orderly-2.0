// 归序 2.0 · 离线助手本地规则：日期解析（纯函数，now 由调用方注入，不读全局时间）

import { CN_CHARS, CN_DIGIT, pad2, parseNumberToken } from './text.ts'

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

export function ymdString(y: number, m: number, d: number): string {
  return `${String(y).padStart(4, '0')}-${pad2(m)}-${pad2(d)}`
}

export function dateTimeString(y: number, m: number, d: number, hh: number, mm: number): string {
  return `${ymdString(y, m, d)}T${pad2(hh)}:${pad2(mm)}`
}

// ---------- 日期解析 ----------

export interface DateMatch {
  index: number
  end: number
  y: number
  m: number
  d: number
  valid: boolean
  periodHint: string | null
}

const MD_TOKEN = `(?:\\d{1,2}|[${CN_CHARS}]{1,3})`

export function scanDates(text: string, now: Date): DateMatch[] {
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

export const COARSE_DATE = /(?:明后天|这周|本周|下周|上周|这个星期|这星期|下星期|下个星期|上星期|上星期|下个月|下月|这个月|本月|上个月|上月|周末|这周末|本周末|下周末|上周末|年底|年初|月初|月中|月底|年末|明年|今年|去年|最近|近期|过几天|过两天|改天|哪天|每周|每星期|每礼拜|每天|每日|每个月|每月|每年|每个|\d{1,2}\s*月份?|\d{4}\s*年)/
