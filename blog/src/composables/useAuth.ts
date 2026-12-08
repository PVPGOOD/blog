import { reactive } from 'vue'
import type { ApiUser } from '@/api/client'

/**
 * 前台不识别登录身份：登录与 /api/auth/* 只在内网管理后台可用，公网请求这些接口一律 404。
 * 保留该组合式函数的形状，评论等组件按「未登录访客」处理。
 */

interface AuthState {
  user: ApiUser | null
  loaded: boolean
  loading: boolean
}

const state = reactive<AuthState>({ user: null, loaded: false, loading: false })

let initPromise: Promise<void> | null = null

export function useAuth() {
  function ensureInit(): Promise<void> {
    initPromise ??= Promise.resolve().then(() => {
      state.user = null
      state.loaded = true
    })
    return initPromise
  }

  return {
    state,
    ensureInit,
    get isAdmin() {
      return state.user?.permissions.includes('comments.moderate') ?? false
    },
  }
}
