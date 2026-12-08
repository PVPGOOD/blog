/**
 * 通用日期 / 字符串 / 头像格式化工具。
 * 这里集中所有跨组件复用的小工具，避免在每个 view 自己实现一份。
 */

/** 短日期 MM-DD（首页等紧凑列表用） */
export function shortDate(iso: string): string {
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return iso
  const m = String(d.getMonth() + 1).padStart(2, '0')
  const day = String(d.getDate()).padStart(2, '0')
  return `${m}-${day}`
}

/** 标准日期 YYYY-MM-DD */
export function isoDate(iso: string): string {
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return iso
  const y = d.getFullYear()
  const m = String(d.getMonth() + 1).padStart(2, '0')
  const day = String(d.getDate()).padStart(2, '0')
  return `${y}-${m}-${day}`
}

/** 友好时间：刚刚 / N 分钟前 / N 小时前 / N 天前 / 日期 */
export function relativeTime(iso: string): string {
  const t = new Date(iso).getTime()
  if (!t) return iso
  const diff = Math.max(0, Date.now() - t)
  const min = 60_000
  if (diff < min) return '刚刚'
  if (diff < 60 * min) return `${Math.floor(diff / min)} 分钟前`
  if (diff < 24 * 60 * min) return `${Math.floor(diff / (60 * min))} 小时前`
  if (diff < 30 * 24 * 60 * min) return `${Math.floor(diff / (24 * 60 * min))} 天前`
  return isoDate(iso)
}

/** 用任意字符串生成稳定的 hue（0-359），头像 / 标签着色用 */
export function avatarHue(seed: string): number {
  let h = 0
  for (let i = 0; i < seed.length; i++) {
    h = (h * 31 + seed.charCodeAt(i)) >>> 0
  }
  return h % 360
}

/** 取首字符做头像文字（中文取首字、英文取首字母大写） */
export function avatarLetter(name: string): string {
  if (!name) return '?'
  const ch = name.trim().charAt(0)
  return /[a-z]/i.test(ch) ? ch.toUpperCase() : ch
}

