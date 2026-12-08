import { onBeforeUnmount, onMounted, ref } from 'vue'
import { observeBackendResponse } from '@/api/contract'

/** uninitialized：后端在线但 GET /api/ready 报告未就绪（数据库未初始化、还没有管理员等） */
export type BackendStatus = 'checking' | 'online' | 'offline' | 'uninitialized'

export interface ReadyCheck {
  key: string
  ok: boolean
  code: string | null
}

const API_BASE = (import.meta.env.VITE_API_BASE ?? '').replace(/\/$/, '')
const RETRY_INTERVAL_MS = 30_000
const TIMEOUT_MS = 6_000
const LAST_ONLINE_KEY = 'backend-last-online-at'

function loadLastOnlineAt(): Date | null {
  if (typeof localStorage === 'undefined') return null
  const raw = localStorage.getItem(LAST_ONLINE_KEY)
  if (!raw) return null
  const value = new Date(raw)
  return Number.isNaN(value.getTime()) ? null : value
}

export function useBackendHealth() {
  const status = ref<BackendStatus>('checking')
  const lastCheckedAt = ref<Date | null>(null)
  const lastOnlineAt = ref<Date | null>(loadLastOnlineAt())
  const pendingChecks = ref<ReadyCheck[]>([])
  let controller: AbortController | null = null
  let retryTimer: number | null = null

  async function check(silent = false) {
    controller?.abort()
    controller = new AbortController()
    if (!silent) status.value = 'checking'

    const timeout = window.setTimeout(() => controller?.abort(), TIMEOUT_MS)
    try {
      if (!navigator.onLine) throw new Error('browser_offline')

      const response = await fetch(`${API_BASE}/api/health`, {
        method: 'GET',
        credentials: 'include',
        cache: 'no-store',
        headers: { Accept: 'application/json' },
        signal: controller.signal,
      })
      observeBackendResponse(response)
      if (!response.ok) throw new Error(`health_${response.status}`)

      const contentType = response.headers.get('content-type') ?? ''
      if (!contentType.includes('application/json')) throw new Error('invalid_health_content_type')

      const payload = await response.json() as { status?: string }
      if (payload.status !== 'ok') throw new Error('invalid_health_payload')

      lastOnlineAt.value = new Date()
      status.value = await readiness(controller.signal)
      localStorage.setItem(LAST_ONLINE_KEY, lastOnlineAt.value.toISOString())
    } catch {
      status.value = 'offline'
    } finally {
      window.clearTimeout(timeout)
      lastCheckedAt.value = new Date()
    }
  }

  /** 读取 /api/ready；旧版后端没有该接口（404）时按已就绪处理 */
  async function readiness(signal: AbortSignal): Promise<BackendStatus> {
    try {
      const response = await fetch(`${API_BASE}/api/ready`, { cache: 'no-store', headers: { Accept: 'application/json' }, signal })
      observeBackendResponse(response)
      if (response.status !== 200 && response.status !== 503) return 'online'
      const payload = await response.json() as { ready?: boolean; checks?: ReadyCheck[] }
      if (payload.ready !== false) {
        pendingChecks.value = []
        return 'online'
      }
      pendingChecks.value = (payload.checks ?? []).filter((c) => !c.ok)
      return 'uninitialized'
    } catch {
      return 'online'
    }
  }

  function retry() {
    void check()
  }

  function handleOnline() {
    retry()
  }

  onMounted(() => {
    void check()
    window.addEventListener('online', handleOnline)
    retryTimer = window.setInterval(() => {
      void check(true)
    }, RETRY_INTERVAL_MS)
  })

  onBeforeUnmount(() => {
    controller?.abort()
    window.removeEventListener('online', handleOnline)
    if (retryTimer !== null) window.clearInterval(retryTimer)
  })

  return { status, lastCheckedAt, lastOnlineAt, pendingChecks, retry }
}
