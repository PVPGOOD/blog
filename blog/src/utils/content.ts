// 注意：不要在这里再导出 renderMarkdown。content.ts 被首屏模块引用，
// 再导出会把 marked 与 highlight.js（约 115KB）一起拉进首屏包。需要渲染时直接从 './markdown' 引入。

export function formatDate(iso: string): string {
  const d = new Date(iso)
  return d.toLocaleDateString('zh-CN', {
    year: 'numeric',
    month: 'short',
    day: 'numeric',
  })
}

/** 日期 + 时间（到分钟），例如 2026年9月17日 19:21 */
export function formatDateTime(iso: string): string {
  return new Date(iso).toLocaleString('zh-CN', {
    year: 'numeric',
    month: 'short',
    day: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    hour12: false,
  })
}

export function estimateReadingTime(text: string): number {
  const cnChars = (text.match(/[\u4e00-\u9fa5]/g) || []).length
  const enWords = text.replace(/[\u4e00-\u9fa5]/g, ' ').split(/\s+/).filter(Boolean).length
  // 中文 ~ 300 字/分钟，英文 ~ 220 词/分钟
  const minutes = cnChars / 300 + enWords / 220
  return Math.max(1, Math.round(minutes))
}
