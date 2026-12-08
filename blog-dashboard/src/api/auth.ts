/* 认证、当前用户与 API Token */
import { API_BASE } from './base'
import { ApiError, json, request } from './http'

/* ============== 认证 ============== */

export interface ApiUser {
  id: string
  username: string
  email: string
  avatarUrl?: string | null
  roles: string[]
  permissions: string[]
  /** 兼容旧界面：拥有 admin 角色时为 admin */
  role: 'admin' | 'user'
}

type MeDto = Omit<ApiUser, 'role'>
const toUser = (u: MeDto): ApiUser => ({ ...u, role: u.roles.includes('admin') ? 'admin' : 'user' })

/** rememberMe：保持登录 30 天（持久 Cookie）；否则关闭浏览器即退出。只影响登录态，不保存密码 */
export async function login(email: string, password: string, rememberMe = false) {
  return toUser(await request<MeDto>('/api/auth/login', json('POST', { email, password, rememberMe })))
}

export const logout = () => request<void>('/api/auth/logout', { method: 'POST' })

/** 初始化向导：还没有管理员时创建第一个管理员（成功后后端已写入会话 Cookie）；已有管理员时 409 setup.completed */
export async function setupAdmin(email: string, username: string, password: string) {
  return toUser(await request<MeDto>('/api/setup/admin', json('POST', { email, username: username || null, password })))
}

export async function fetchMe(): Promise<ApiUser | null> {
  try {
    return toUser(await request<MeDto>('/api/auth/me'))
  } catch (e) {
    if (e instanceof ApiError && e.status === 401) return null
    throw e
  }
}

export interface AuthProvider {
  id: string
  displayName: string
  type: string
}

/*
 * 第三方登录（OIDC）：后端已支持，登录页还没有接入。接入时用 fetchAuthProviders 列出按钮、externalLoginUrl 生成跳转地址。
 */
/** @public */
export const fetchAuthProviders = () => request<AuthProvider[]>('/api/auth/providers')

/** @public */
export function externalLoginUrl(provider: string, returnUrl: string) {
  return `${API_BASE}/api/auth/external/${encodeURIComponent(provider)}/start?returnUrl=${encodeURIComponent(returnUrl)}`
}

/* ============== API Token ============== */

export interface AdminTokenItem {
  id: string
  name: string
  prefix: string
  scopes: string[]
  expiresAt?: string | null
  createdAt: string
  lastUsedAt?: string | null
  revokedAt?: string | null
  active: boolean
}

export interface CreatedToken extends AdminTokenItem {
  /** 仅创建时返回一次 */
  token: string
}

export interface PermissionDefinition {
  name: string
  description: string
}

export const fetchPermissions = () => request<PermissionDefinition[]>('/api/admin/permissions')
export const fetchTokens = () => request<AdminTokenItem[]>('/api/admin/tokens')

export async function createTokenApi(name: string, scopes: string[], expiresInDays?: number): Promise<CreatedToken> {
  const res = await request<{ token: AdminTokenItem; rawToken: string }>('/api/admin/tokens', json('POST', { name, scopes, expiresInDays: expiresInDays ?? null }))
  return { ...res.token, token: res.rawToken }
}

export const revokeToken = (id: string) => request<AdminTokenItem>(`/api/admin/tokens/${id}/revoke`, { method: 'POST' })
export const deleteToken = (id: string) => request<void>(`/api/admin/tokens/${id}`, { method: 'DELETE' })
