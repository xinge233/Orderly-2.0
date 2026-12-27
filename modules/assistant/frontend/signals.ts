// 归序 2.0 · 离线助手本地规则：多动作、否定等安全信号（纯函数，不改变任何状态）

// ---------- 多动作信号 ----------

export const PAGE_TARGET =
  '(?:外观设置|外观页面|外观页|外观界面|外观|主题设置|主题|界面设置|皮肤设置|皮肤|样式设置|' +
  '历史记录页面|历史记录|历史页面|历史页|历史界面|浏览历史|操作历史|历史|' +
  '首页面|主页面|首页|主页|起始页|初始页|主界面|主页面|' +
  '文件管理页面|文件管理|文件列表|文件页面|文件页|文件|文档页面|文档页|文档|' +
  '日程管理页面|日程管理|日程页面|日程页|日程界面|日程表|日程|日历页面|日历页|日历)'

const LOOSE_OPEN_RE = new RegExp(
  `(?:打开|进入|切到|切换到|跳转到|跳到|转到|前往|回到|返回|回|去)\\s*(?:一下)?\\s*(?:我的)?\\s*${PAGE_TARGET}`, 'g')

export const VERB_SRC = '(?:搜索|搜一搜|搜一下|搜|检索|查找一下|查找|查一下|查一查|查查|查询|找一下|找一找|找找|找)'

const LOOSE_SEARCH_RE = new RegExp(
  `${VERB_SRC}[^，,。.!！?？;；]{0,16}?(?:文件|文档)` +
  '|(?:文件|文档)(?:搜索|查找|检索|查询)' +
  '|在\\s*(?:我的|本地|所有|全部)?\\s*(?:文件|文档)(?:夹)?\\s*(?:里|中|内|里面|当中|中间)\\s*' + VERB_SRC +
  '|关键词\\s*(?:搜索|搜|查找|找|检索|查询)?\\s*(?:文件|文档)', 'g')

const LOOSE_AGENDA_RE =
  /(?:查看|查一下|查询|查查|看看|看一下|列出|显示|有什么|有啥|有哪些|是什么|哪些)[^，,。.!！?？;；]{0,16}?(?:日程|议程|待办事项|待办|行程|安排|会议|计划|活动|日历)/

// 逗号/分句连接词之后又出现其他动作（删除、取消、修改、打开、搜索、发消息、买东西等），说明是复合请求。
const OTHER_ACTION_TAIL_RE =
  /(?:[，,；;。]|并且|然后|接着|同时|顺便|另外|还要|以及|再|并)\s*(?:帮我|请|帮忙)?\s*(?:把|将)?[^，,。；;！？!?]{0,8}?(?:删除|删掉|取消|修改|更改|改到|改成|调整|移到|推迟|提醒|设置|发送|分享|关闭|打开|进入|搜索|查找|查看|播放|预订|新建|创建|添加|记录|记下|安排|预约|确认|通知|联系|告诉|回复|转发|打印|邮寄|购买|买|下单|付款|支付|转账|发消息|发邮件|发微信|发短信|发通知|发文件|发|打电话|订餐|点餐|叫车|打车|续费|缴费|报名|充值|导出|备份|上传|下载|安装|卸载|登录|退出|注册|注销)/

const ACTION_WORD_RE = /(?:删除|删掉|取消|修改|更改|改到|改成|调整|移到|推迟|提醒|设置|发送|分享|关闭|打开|进入|搜索|查找|查看|播放|预订|新建|创建|添加|记录|记下|安排|预约|确认|通知|联系)/

// 祈使性的删除/取消/修改（排除“取消吗”“是否取消”这类只读询问）。
export const DESTRUCTIVE_RE = /(?<!是否|要不要|会不会|有没有)(?:删除|删掉|取消|修改|更改|改到|改成|调整|移到|推迟|重置|清空)(?!了吗|吗|么|了没|没有|呢)/

/** 主创建线索之外是否还夹带其他动作：线索之前的动作词，或线索之后的分句动作。 */
export function hasOtherAction(text: string, cue: { index: number; end: number }): boolean {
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

export function looseOpenCount(text: string): number { return countMatches(LOOSE_OPEN_RE, text) }
export function looseSearchCount(text: string): number { return countMatches(LOOSE_SEARCH_RE, text) }
export function looseAgenda(text: string): boolean { return LOOSE_AGENDA_RE.test(text) }

// ---------- 否定 / 犹豫 / 撤回信号 ----------
// 只有明确的肯定新建请求才允许进入 create。否定词、犹豫词、句末撤回都只阻止写入提案，
// 不会产生任何替代写入；纯只读的疑问（如“明天的会议取消吗”）不受影响。

const CLAUSE_BREAK_RE = /[，,。；;！!？?\n]/
const NEGATION_RE = /(?:不要|不用|不必|不需要|无需|无须|请勿|勿|别(?:再|帮我|帮忙|给我|新建|创建|新增|添加|记录|预约|约|订|安排|把|将)|不想|不打算|没打算|不准备|不计划|没有必要|没必要|用不着|用不到|不再|并不|没有要|没想好|没决定|不考虑|不新建|不创建|不新增|不安排|不预约|不添加|不记录|不记了|不加了|不建了|不约了|不排了)/
const HESITATION_RE = /(?:要不要|是否|不知道|不确定|不清楚|犹豫|可能|也许|或许|大概|说不定|考虑(?:一下)?|看看|想想)/
const NOT_NEGATION_BIE_RE = /(?:特|区|分|类|性|级|识|告|离|个)别/

/** 位于 index 的动作是否处在否定/犹豫分句中；只看当前分句，避免被标题里更早的“不”误伤。 */
export function isNegatedAt(text: string, index: number): boolean {
  const before = text.slice(0, index)
  let start = 0
  for (let i = before.length - 1; i >= 0; i--) {
    if (CLAUSE_BREAK_RE.test(before[i])) { start = i + 1; break }
  }
  const clause = before.slice(start)
  if (NEGATION_RE.test(clause) || HESITATION_RE.test(clause)) return true
  if (/别\s*$/.test(clause) && !NOT_NEGATION_BIE_RE.test(clause.trimEnd())) return true
  if (/不\s*$/.test(clause)) return true
  return false
}

// 句末撤回：“新建日程……不用了 / 算了 / 取消吧 / 先不建了”不再当作肯定命令。
const WITHDRAW_TAIL_RE =
  /(?:(?:不用|不要|不必|不需要|无需)(?:再)?(?:新建|创建|新增|添加|安排|预约|记录|建|加|记|约|订|排|弄|办|去)?了?|算了|作罢了?|取消(?:掉)?|不去了?|不办了?|不弄了?|不建了?|不约了?|先不(?:新建|创建|安排|建|弄|办|记|约|订)了?)(?:[吧啊呀呢嘛吗啦了。.!！~～\s]*)$/

export function endsWithWithdrawal(text: string): boolean {
  return WITHDRAW_TAIL_RE.test(text)
}

// 句末撤回的更严格形式：只认“不用了/不用建了/算了/取消吧/先不建了”等明确的收尾措辞。
// 它不会把只读疑问“明天的会议取消吗”或祈使“把明天的会议取消”误判为撤回（这两者另有能力边界处理）。
const SOFT_WITHDRAWAL_TAIL_RE =
  /(?:(?:不用|不要|不必|不需要|无需)(?:再)?(?:新建|创建|新增|添加|安排|预约|记录|建|加|记|约|订|排|弄|办|去)?了|算了|作罢了?|取消吧|取消掉了?|不去了?|不办了?|不弄了?|不建了?|不约了?|先不(?:新建|创建|安排|建|弄|办|记|约|订)了?)[吧啊呀呢啦。.!！~～\s]*$/

export function endsWithSoftWithdrawal(text: string): boolean {
  return SOFT_WITHDRAWAL_TAIL_RE.test(text)
}
