/* SEO 诊断与 IndexNow */
import { json, request } from './http'

/* ============== SEO 诊断 ============== */

export interface SeoDiagnosticItem {
  key: string
  title: string
  status: 'ok' | 'warn' | 'fail' | 'info'
  detail?: string | null
  fixHint?: string | null
  severity: 'high' | 'medium' | 'low' | 'info'
  category: string
  target?: { type: string; id: string; label?: string | null } | null
}

export interface SeoDiagnostics {
  checkedAt: string
  healthScore: number
  items: SeoDiagnosticItem[]
  summary: { total: number; ok: number; warn: number; fail: number; info: number }
}

export async function fetchSeoDiagnostics(): Promise<SeoDiagnostics> {
  const r = await request<{ score: number; passed: number; total: number; checkedAt: string; items: SeoDiagnosticItem[] }>('/api/admin/seo/diagnostics')
  const count = (s: string) => r.items.filter((i) => i.status === s).length
  return {
    checkedAt: r.checkedAt,
    healthScore: r.score,
    items: r.items,
    summary: { total: r.items.length, ok: count('ok'), warn: count('warn'), fail: count('fail'), info: count('info') },
  }
}

/** 推送到 IndexNow：不传路径时推送全站可收录页面。推送在后台异步进行，结果见 fetchIndexNowStatus().recent */
export const submitIndexNow = (paths?: string[]) =>
  request<{ submitted: number; configured: boolean; error?: string | null }>('/api/admin/seo/indexnow', json('POST', { paths: paths ?? null }))

export interface IndexNowAttempt {
  at: string
  /** manual = 后台手动推送；content = 文章发布、修改、下线时自动推送 */
  trigger: 'manual' | 'content' | string
  urlCount: number
  /** 最多前 5 个 */
  urls: string[]
  /** IndexNow 返回的状态码，0 = 请求失败 */
  status: number
  success: boolean
  result: string
}

export interface IndexNowStatus {
  configured: boolean
  seoEnabled: boolean
  keyLocation: string | null
  /** 只有 verify=true 时才有：从公网读取密钥文件的结果 */
  keyCheck: { ok: boolean; message: string } | null
  /** 最近 20 次推送，新的在前（保存在后端内存中，重启后清空） */
  recent: IndexNowAttempt[]
}

export const fetchIndexNowStatus = (verify = false) =>
  request<IndexNowStatus>(`/api/admin/seo/indexnow${verify ? '?verify=true' : ''}`)
