// 归序 2.0 · 离线助手本地规则：文本规范化与中文数字（纯函数，无副作用）

export const CN_DIGIT: Record<string, number> = {
  零: 0, 〇: 0, 一: 1, 二: 2, 两: 2, 三: 3, 四: 4, 五: 5, 六: 6, 七: 7, 八: 8, 九: 9,
}
export const CN_CHARS = '零〇一二两三四五六七八九十'

export function pad2(n: number): string {
  return String(n).padStart(2, '0')
}

/** 解析阿拉伯数字或 0..59 的中文数字（如 三、十、十二、二十三、零五）。 */
export function parseNumberToken(token: string): number | null {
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

export function normalize(input: string): string {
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
