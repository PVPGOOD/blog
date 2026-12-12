/**
 * 前后端契约：本前端接受哪些后端版本。
 *
 * 后端版本号来自 git tag（vX.Y.Z → X.Y.Z）。后端每个响应都带 `X-Api-Version: <version>+<短 commit>`，
 * 前端**每次请求后端**都用 observeBackendResponse 核对它是否在下面写死的范围内。
 * 后端做了不兼容的接口改动时升 minor（0.x 阶段）或 major，并同步修改这里。
 *
 *   接受：min <= 版本 < below，比较时忽略预发布后缀（0.1.0-rc.2 按 0.1.0 算）
 *   非 tag 构建（版本是短 SHA）或本地 dev：无法判断，视为 unversioned，只记录不拦截
 *   同一个版本值只判断、记录一次；后端中途升级（值变化）会重新判断
 */
import { reactive } from 'vue'
import { API_BASE } from './base'

export const ACCEPTED_BACKEND = { min: '0.4.0', below: '0.5.0' } as const

export const ACCEPTED_BACKEND_TEXT = `>=${ACCEPTED_BACKEND.min} <${ACCEPTED_BACKEND.below}`

export const API_VERSION_HEADER = 'X-Api-Version'

/** 本前端的构建信息，构建时由 vite.config.ts 注入 */
export const FRONTEND_BUILD = __APP_BUILD__

export interface BackendVersion {
  name: string
  version: string
  commit: string | null
  shortCommit: string | null
  buildTime: string | null
  startedAt: string
  uptimeSeconds: number
  runtime: string
}

export type ContractState = 'unknown' | 'ok' | 'incompatible' | 'unversioned' | 'unreachable'

/** 最近一次核对的结果（响应式，界面可直接使用） */
export const backendContract = reactive<{
  state: ContractState
  /** 响应头原值，例如 0.1.0+ea1647b7 */
  header: string | null
  version: string | null
  shortCommit: string | null
  /** GET /api/version 的完整信息（按需加载，见 loadBackendDetails） */
  details: BackendVersion | null
  error: string | null
}>({ state: 'unknown', header: null, version: null, shortCommit: null, details: null, error: null })

type Semver = [number, number, number]

export function parseSemver(v: string): Semver | null {
  const m = /^v?(\d+)\.(\d+)\.(\d+)(?:-[0-9A-Za-z.-]+)?(?:\+.*)?$/.exec(v.trim())
  return m ? [Number(m[1]), Number(m[2]), Number(m[3])] : null
}

function compare(a: Semver, b: Semver): number {
  for (let i = 0; i < 3; i++) if (a[i] !== b[i]) return a[i]! - b[i]!
  return 0
}

/** true / false；版本不是 semver 时返回 null（无法判断） */
export function isAccepted(version: string): boolean | null {
  const v = parseSemver(version)
  if (!v) return null
  return compare(v, parseSemver(ACCEPTED_BACKEND.min)!) >= 0 && compare(v, parseSemver(ACCEPTED_BACKEND.below)!) < 0
}

/**
 * 每次收到后端响应时调用：读取 X-Api-Version 并核对契约。
 * 响应没有该头（旧后端、被代理剥掉、跨域未暴露）时不改变状态。
 */
export function observeBackendResponse(response: Response) {
  const header = response.headers.get(API_VERSION_HEADER)
  if (!header || header === backendContract.header) return

  const plus = header.indexOf('+')
  const version = plus >= 0 ? header.slice(0, plus) : header
  const accepted = isAccepted(version)

  backendContract.header = header
  backendContract.version = version
  backendContract.shortCommit = plus >= 0 ? header.slice(plus + 1) : null
  backendContract.state = accepted === null ? 'unversioned' : accepted ? 'ok' : 'incompatible'
  backendContract.error = null
  if (backendContract.details && backendContract.details.version !== version) backendContract.details = null

  logContract()
}

/** 请求后端失败（网络错误）时调用，仅在还没有任何核对结果时标记为 unreachable */
export function observeBackendFailure(error: unknown) {
  if (backendContract.header) return
  backendContract.state = 'unreachable'
  backendContract.error = error instanceof Error ? error.message : String(error)
}

/** 读取 GET /api/version 的完整构建信息（commit、构建时间等），同时完成一次契约核对 */
export async function loadBackendDetails(timeoutMs = 5000): Promise<void> {
  try {
    const res = await fetch(`${API_BASE}/api/version`, { signal: AbortSignal.timeout(timeoutMs), cache: 'no-store' })
    observeBackendResponse(res)
    if (!res.ok) throw new Error(`HTTP ${res.status}`)
    backendContract.details = (await res.json()) as BackendVersion
  } catch (e) {
    observeBackendFailure(e)
  }
}

function logContract() {
  const fe = `frontend ${FRONTEND_BUILD.version ?? 'dev'}${FRONTEND_BUILD.commit ? '+' + FRONTEND_BUILD.commit.slice(0, 8) : ''}`
  const line = `[contract] ${fe}; backend ${backendContract.header}; accepts ${ACCEPTED_BACKEND_TEXT} → ${backendContract.state}`
  if (backendContract.state === 'incompatible') console.warn(line)
  else console.info(line)
}
