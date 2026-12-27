// 归序 2.0 · 离线助手本地规则：页面 / 文件搜索 / 新建线索 / 帮助等意图识别（纯函数）

import { PAGE_TARGET, VERB_SRC } from './signals.ts'

export type Page = 'schedule' | 'files' | 'home' | 'history' | 'appearance'

// ---------- 打开页面 ----------

const OPEN_PREFIX = '(?:请|麻烦|劳驾|帮我|帮助我|帮帮我|帮忙|给我|我想要|我想|我要|能不能帮我|可以帮我|能否帮我|能帮我|可以|能不能|能否)*'
const OPEN_VERB = '(?:打开|进入|切到|切换到|跳转到|跳到|转到|前往|回到|返回|回|去|查看|看看|看一下|显示)'
const OPEN_RE = new RegExp(
  `^\\s*${OPEN_PREFIX}\\s*(?:帮我|给我)?\\s*${OPEN_VERB}\\s*(?:一下)?\\s*(?:我的)?\\s*(${PAGE_TARGET})\\s*(?:页面|页|界面)?\\s*(?:吧|啊|呀|哦|谢谢|一下)?\\s*[。.!！~～？?]*$`)

export function matchOpen(text: string): Page | null {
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

export function matchSearch(text: string): { keyword: string } | null {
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

export function findCreateCues(text: string): Array<{ index: number; end: number; text: string }> {
  const out: Array<{ index: number; end: number; text: string }> = []
  CUE_RE.lastIndex = 0
  let m: RegExpExecArray | null
  while ((m = CUE_RE.exec(text)) !== null) {
    if (m[0].length === 0) { CUE_RE.lastIndex++; continue }
    const matched = m[0]
    const before = m.index > 0 ? text[m.index - 1] : ''
    const after = text[m.index + matched.length] ?? ''
    if (matched === '安排' || matched === '预约') {
      const prevPolite = before === '' || /[\s，,。.：:；;！!？?、]/.test(before) || '请帮我忙烦给要想能可以是来快就先那好行再问必用量算备划别着虑'.includes(before)
      const prevTimeOrDate = '点分午晚早晨天日号周一二三四五六日十年月0123456789'.includes(before) && before !== ''
      const afterNounLike = after === '' || /^[\s，,。.：:；;！!？?、的是有了吗呢吧啊嘛表方在如下见为]/.test(after)
      if (!prevPolite && !prevTimeOrDate) continue
      // “能不能安排”“是否要预约”里的安排/预约是动词而非名词：虽然位于句末（后被清空），仍作为创建线索交给否定/犹豫安全判断处理。
      const modalVerbAtEnd = after === '' && /(?:能不能|能否|可不可以|要不要|是否要|该不该|可以不)$/.test(text.slice(0, m.index))
      if (afterNounLike && !modalVerbAtEnd) continue
      if (matched === '安排' && /^(?:机制|流程|规则)/.test(after)) continue
      if (matched === '预约' && /^(?:记录|列表|历史|详情|信息|情况|人数|时间|单)/.test(after)) continue
    }
    out.push({ index: m.index, end: m.index + matched.length, text: matched })
  }
  return out
}

export const NON_TITLE = new Set([
  '', '会议', '日程', '日程安排', '会议日程', '安排', '待办', '待办事项', '事项', '事件', '提醒', '活动', '约会', '会',
  '开会', '一个会议', '一个日程', '一个会', '会议室', '会议安排', '工作安排', '行程',
])

export function cleanTitle(rawChars: string[]): string {
  let t = rawChars.join('')
  const edge = /^[\s，,。.、；;:：！!？?~～\-—–_]+|[\s，,。.、；;:：！!？?~～\-—–_]+$/g
  // 句首寒暄/应答语必须紧跟标点或空白才剥离，避免误伤“好的复盘”这类真实标题。
  const interjection = /^(?:不用谢|不谢|不客气|别客气|谢谢(?:你)?|多谢|你好|您好|嗨|好的|好吧|好|那个|请问|请教一下|不好意思|打扰了?|拜托了?|麻烦了?|嗯+|哦+)[\s，,。.!！~～:：]+/
  let prev = ''
  for (let i = 0; i < 8; i++) {
    prev = t
    t = t.replace(edge, '')
    t = t.replace(interjection, '').trim()
    // 提醒式的委婉前缀（别忘了帮我…/记得帮我…）同样不是标题内容。
    t = t.replace(/^(?:(?:别忘了|别忘记|不要忘了|不要忘记|记得))?(?:请|麻烦|劳驾|帮我|帮助我|帮帮我|帮忙|给我|我想要|我想|我要|能不能帮我|可以帮我|能否帮我|能帮我|可以|能不能|能否)+/, '').trim()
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
  t = t.replace(edge, '')
  t = t.replace(/\s+/g, ' ')
  return t
}

// ---------- 显式帮助 ----------

export function isHelpQuestion(text: string): boolean {
  const t = text.trim()
  if (/^(?:请)?(?:帮助|帮助我|帮帮我|help|使用说明|使用帮助|说明书|说明|用法|怎么用|怎么使用|如何使用|操作说明|命令|命令列表|功能列表|功能|你能做什么|你能干什么|你会什么|你会做什么|你可以做什么|能做什么|能帮我做什么|可以做什么|有什么功能|有哪些功能|有什么命令|有哪些命令|支持什么|支持哪些功能|支持哪些命令|你能帮我什么|你可以帮我什么|你能帮我做什么|你可以帮我做什么|怎么玩|咋用|咋使用|有什么命令可以用)[\s!！。.？?~～]*$/i.test(t)) return true
  if (/^(?:怎么|如何|怎样|咋|咋样)(?:才能|可以|能|去|来)?\s*(?:新建|创建|新增|添加|安排|预约|记录|搜索|搜|查找|找|打开|进入|查看|查|看|使用|用|切换|回到|返回|操作|设置)/.test(t)) return true
  if (/(?:新建|创建|新增|添加|安排|预约|搜索|查找|打开|进入|使用|查看)(?:日程|会议|文件|页面|外观|历史)?[^，,。.!！?？]{0,8}?(?:怎么弄|怎么用|怎么操作|如何使用|如何用|怎么使用|咋用|怎么建|怎么创建|怎么搜索|怎么查|怎么找|怎么打开|怎么添加|怎么新建)/.test(t)) return true
  if (/^(?:你|您)?(?:能|可以|会不会|支持)(?:不能|不可以)?(?:帮我|帮忙)?(?:新建|创建|新增|添加|安排|预约|搜索|搜|查找|找|打开|进入|查看|查|切换|回到|返回)(?:日程|会议|文件|页面|外观|历史)?(?:吗|么|嘛|不)[？?。.!！]*$/.test(t)) return true
  return false
}
