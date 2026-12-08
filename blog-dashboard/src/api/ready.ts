/**
 * 就绪检查与初始化向导（后端 GET /api/ready、POST /api/setup/admin）。
 *
 * 管理后台只经内网 Caddy 访问，Caddy 反代时注入 X-Admin-Gateway，后端据此返回 scope=admin 的详细报告。
 * 若拿到 scope=public，说明网关密钥没有生效（后端未配置 ADMIN_GATEWAY_KEY，或与 Caddy 注入的不一致）。
 */
import { API_BASE } from './base'
import { observeBackendFailure, observeBackendResponse } from './contract'

export interface ReadyCheck {
  key: string
  ok: boolean
  code: string | null
  detail: string | null
}

export interface ReadyReport {
  ready: boolean
  scope: 'public' | 'admin'
  checks: ReadyCheck[]
  setupAvailable: boolean | null
}

export type ReadyResult =
  | { kind: 'report'; report: ReadyReport }
  /** 后端没有 /api/ready（旧版本）或返回了意外状态 */
  | { kind: 'unsupported'; status: number }
  | { kind: 'unreachable'; error: string }

export async function fetchReady(timeoutMs = 6000): Promise<ReadyResult> {
  try {
    const res = await fetch(`${API_BASE}/api/ready`, { cache: 'no-store', headers: { Accept: 'application/json' }, signal: AbortSignal.timeout(timeoutMs) })
    observeBackendResponse(res)
    if (res.status !== 200 && res.status !== 503) return { kind: 'unsupported', status: res.status }
    const report = (await res.json()) as ReadyReport
    if (typeof report.ready !== 'boolean') return { kind: 'unsupported', status: res.status }
    return { kind: 'report', report }
  } catch (e) {
    observeBackendFailure(e)
    return { kind: 'unreachable', error: e instanceof Error ? e.message : String(e) }
  }
}
