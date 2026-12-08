import { reactive } from 'vue'
import { fetchMe, login as apiLogin, logout as apiLogout, type ApiUser } from '@/api/auth'

interface AuthState {
  user: ApiUser | null
  loaded: boolean
  loading: boolean
  error: string
}

const state = reactive<AuthState>({
  user: null,
  loaded: false,
  loading: false,
  error: '',
})

let initPromise: Promise<void> | null = null

export function useAuth() {
  function ensureInit(): Promise<void> {
    if (initPromise) return initPromise
    initPromise = (async () => {
      state.loading = true
      try {
        state.user = await fetchMe()
      } catch {
        state.user = null
      } finally {
        state.loading = false
        state.loaded = true
      }
    })()
    return initPromise
  }

  async function login(email: string, password: string, rememberMe = false) {
    state.loading = true
    state.error = ''
    try {
      state.user = await apiLogin(email, password, rememberMe)
      state.loaded = true
    } catch (error) {
      state.error = (error as Error).message || '登录失败'
      throw error
    } finally {
      state.loading = false
    }
  }

  async function logout() {
    try {
      await apiLogout()
    } finally {
      state.user = null
    }
  }

  /** 初始化向导创建管理员后，后端已登录，直接写入当前用户 */
  function signedIn(user: ApiUser) {
    state.user = user
    state.loaded = true
    initPromise = Promise.resolve()
  }

  return { state, ensureInit, login, logout, signedIn }
}
