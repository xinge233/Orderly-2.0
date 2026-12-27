// 归序 2.0 · 离线助手本地规则：时段解析与 12/24 小时制归一（纯函数）

import { CN_CHARS, parseNumberToken } from './text.ts'

export interface ParsedClock {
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

export function findClocks(text: string): ParsedClock[] {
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

export type ClockResolution =
  | { ok: true; hour: number; minute: number }
  | { ok: false; reason: 'ambiguous' | 'invalid' }

export function resolveClock(periodRaw: string | null, hour: number, minute: number, format: 'colon' | 'dian'): ClockResolution {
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

export const RANGE_SEPARATOR = /^(?:到|至|~|～|-|—|–|－|―|−)$/
export const NEXT_DAY_PERIODS = new Set(['凌晨', '清晨', '早上', '早晨'])
