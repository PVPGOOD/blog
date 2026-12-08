import { reactive } from 'vue'
import { fetchReady, type ReadyResult } from '@/api/ready'

/**
 * 后端就绪状态（整个后台共享）。路由守卫在进入任何页面前确认一次；
 * 就绪后不再重复请求，未就绪时每次导航都会重新检查。
 */
const state = reactive<{ result: ReadyResult | null; checking: boolean }>({ result: null, checking: false })

/** 就绪（或旧版后端没有 /api/ready）时可以进入登录与管理页面 */
export function isUsable(result: ReadyResult | null): boolean {
  if (!result) return false
  if (result.kind === 'unsupported') return true
  return result.kind === 'report' && result.report.scope === 'admin' && result.report.ready
}

export function useReadiness() {
  async function refresh(): Promise<ReadyResult> {
    state.checking = true
    try {
      state.result = await fetchReady()
      return state.result
    } finally {
      state.checking = false
    }
  }

  async function ensure(): Promise<ReadyResult> {
    if (state.result && isUsable(state.result)) return state.result
    return refresh()
  }

  return { state, refresh, ensure }
}
