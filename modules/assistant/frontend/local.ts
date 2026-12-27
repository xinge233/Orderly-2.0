// 归序 2.0 · 离线助手本地规则解析入口
// 只编排下列纯函数：文本规范化、日期、时段、意图线索与安全信号；无依赖、无副作用、不访问网络/文件/全局状态。
// 只把“明确且完整”的中文新建日程请求识别为 create；其余写入一律不产生。

import { normalize } from './text.ts'
import { scanDates, COARSE_DATE, ymdString, dateTimeString } from './dates.ts'
import { findClocks, resolveClock, RANGE_SEPARATOR, NEXT_DAY_PERIODS } from './times.ts'
import { looseOpenCount, looseSearchCount, looseAgenda, hasOtherAction, DESTRUCTIVE_RE, isNegatedAt, endsWithWithdrawal, endsWithSoftWithdrawal } from './signals.ts'
import { matchOpen, matchSearch, findCreateCues, cleanTitle, NON_TITLE, isHelpQuestion } from './intents.ts'
import type { Page } from './intents.ts'
import { HELP_MESSAGE, CLARIFY } from './messages.ts'

export type LocalIntent =
  | { kind: 'open'; page: Page }
  | { kind: 'agenda'; date: string }
  | { kind: 'search'; keyword: string }
  | { kind: 'create'; title: string; start: string; end: string }
  | { kind: 'help'; message: string }
  | { kind: 'unknown' }

function clarify(message: string): LocalIntent {
  return { kind: 'help', message }
}

// ---------- 主入口 ----------

export function parseLocal(input: string, now: Date = new Date()): LocalIntent {
  const text = normalize(input)
  if (!text) return { kind: 'unknown' }

  // 1. 明确的帮助/用法提问优先，避免被当成新建或打开命令。
  if (isHelpQuestion(text)) return { kind: 'help', message: HELP_MESSAGE }

  // 2. 新建日程：只有同时具备肯定且唯一的创建线索、唯一有效日期、明确起止时间、非空标题且无其他动作时才输出 create。
  const cues = findCreateCues(text)
  // 没有标准创建动词、但明显在撤回一个日程请求（“明天…项目评审不用建了/算了”）时，也只澄清、不猜测。
  if (cues.length === 0 && endsWithSoftWithdrawal(text) &&
    /(?:新建|创建|新增|添加|安排|预约|日程|会议|待办|行程|活动|项目|评审|体检)/.test(text)) {
    return clarify(CLARIFY.negated)
  }
  if (cues.length > 0) {
    // 否定、犹豫或句末撤回只用于阻止写入提案；不生成任何替代写入。
    // 否定词通常位于线索之前（“不要新建日程…”“别帮我安排…”），因此检查到线索末尾为止。
    if (cues.some(cue => isNegatedAt(text, cue.end)) || endsWithWithdrawal(text)) return clarify(CLARIFY.negated)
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
    const destructive = DESTRUCTIVE_RE.exec(text)
    if (destructive) {
      // 否定式的“不要取消/别删除”同样不产生写入；只读疑问句（取消吗/是否取消）已由 DESTRUCTIVE_RE 排除。
      if (isNegatedAt(text, destructive.index)) return clarify(CLARIFY.negated)
      return clarify(CLARIFY.unsupportedWrite)
    }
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
