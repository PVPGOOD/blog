/* 审计日志 */
import { type Paged, request } from './http'

/* ============== 审计日志 ============== */

export interface AuditRecord {
  id: string
  occurredAt: string
  source: 'http' | 'event'
  actorKind: string
  actorId?: string | null
  actorName?: string | null
  action: string
  targetType?: string | null
  targetId?: string | null
  summary?: string | null
  statusCode?: number | null
  method?: string | null
  path?: string | null
  ipHash?: string | null
}

export function fetchAudit(params: { action?: string; targetType?: string; targetId?: string; page?: number; pageSize?: number } = {}) {
  const usp = new URLSearchParams()
  for (const [key, value] of Object.entries(params)) if (value !== undefined && value !== '') usp.set(key, String(value))
  return request<Paged<AuditRecord>>(`/api/admin/audit?${usp.toString()}`)
}
