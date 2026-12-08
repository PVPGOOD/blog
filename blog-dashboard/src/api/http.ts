/**
 * 后台与 Blog.Api 通信的请求核心；各领域的接口在同目录按后端模块拆分（auth、content、links、seo…）。
 *
 * 错误统一为 ApiError（来源于后端 ProblemDetails：code / fieldErrors / retryAfterSec）。
 * 乐观并发：带版本的资源返回 ETag，写接口通过 If-Match 回传，冲突时返回 412。
 */

import { API_BASE } from './base'
import { observeBackendFailure, observeBackendResponse } from './contract'

export class ApiError extends Error {
  status: number
  body: unknown
  code?: string
  retryAfterSec?: number
  fieldErrors?: Record<string, string[]>

  constructor(status: number, message: string, body: unknown, opts?: { code?: string; retryAfterSec?: number; fieldErrors?: Record<string, string[]> }) {
    super(message)
    this.status = status
    this.body = body
    this.code = opts?.code
    this.retryAfterSec = opts?.retryAfterSec
    this.fieldErrors = opts?.fieldErrors
  }
}

let onUnauthorized: ((path: string) => void) | null = null
export function registerUnauthorizedHandler(fn: (path: string) => void) {
  onUnauthorized = fn
}

const CODE_MESSAGES: Record<string, string> = {
  'auth.unauthenticated': '未登录或登录已过期',
  'auth.forbidden': '没有权限执行此操作',
  'identity.invalid-credentials': '邮箱或密码错误',
  'setup.completed': '已经创建过管理员，请直接登录',
  'identity.invalid-email': '邮箱格式不正确',
  'identity.invalid-password': '密码长度不符合要求',
  'rate-limit.exceeded': '操作太频繁，请稍后再试',
  'concurrency.version-mismatch': '内容已被其他人修改，请刷新后再保存',
  'concurrency.if-match-required': '缺少版本信息，请刷新后再保存',
  'content.post-not-found': '文章不存在',
  'moderation.rejected': '内容未通过审核',
  'media.storage-not-configured': '对象存储未配置',
  'links.duplicate-url': '这个网址已经存在',
  'content.repository-not-connected': '还没有连接内容仓库',
  'content.invalid-token': 'Gitea 令牌无效或已过期',
  'content.gitea-unreachable': '无法连接 Gitea，请检查地址是否正确、后端能否访问',
}

export function formatApiError(e: unknown, fallback = '请求失败'): string {
  if (e instanceof ApiError) {
    if (e.status === 0) return e.message || '网络异常，请检查连接'
    if (e.code === 'rate-limit.exceeded' && e.retryAfterSec) return `操作太频繁，请 ${e.retryAfterSec} 秒后再试`
    if (e.fieldErrors) {
      const [field, messages] = Object.entries(e.fieldErrors)[0] ?? []
      if (field !== undefined) return `${field}：${messages?.[0] ?? '格式不正确'}`
    }
    if (e.code && CODE_MESSAGES[e.code]) return CODE_MESSAGES[e.code]
    return e.message || fallback
  }
  if (e instanceof Error) return e.message || fallback
  return fallback
}

export interface Envelope<T> {
  data: T
  etag: string | null
}

export async function send<T>(path: string, init: RequestInit = {}): Promise<Envelope<T>> {
  const headers = new Headers(init.headers)
  if (init.body && !headers.has('Content-Type')) headers.set('Content-Type', 'application/json')

  let res: Response
  try {
    res = await fetch(`${API_BASE}${path}`, { ...init, headers, credentials: 'include' })
    // 每次请求后端都核对 X-Api-Version 与前端写死的可接受范围（见 contract.ts）
    observeBackendResponse(res)
  } catch (e) {
    observeBackendFailure(e)
    throw new ApiError(0, `网络异常：${(e as Error).message}`, null)
  }

  const etag = res.headers.get('ETag')
  if (res.status === 204) return { data: undefined as T, etag }

  const text = await res.text()
  let body: unknown = null
  if (text) {
    try { body = JSON.parse(text) } catch { body = text }
  }
  if (res.ok) return { data: body as T, etag }

  const problem = (body && typeof body === 'object' ? body : {}) as { code?: string; detail?: string; errors?: Record<string, string[]>; retryAfterSeconds?: number }
  if (res.status === 401 && onUnauthorized) {
    try { onUnauthorized(path) } catch { /* ignore */ }
  }
  throw new ApiError(res.status, problem.detail ?? `HTTP ${res.status}`, body, {
    code: problem.code,
    fieldErrors: problem.errors && Object.keys(problem.errors).length ? problem.errors : undefined,
    retryAfterSec: problem.retryAfterSeconds,
  })
}

export async function request<T>(path: string, init: RequestInit = {}): Promise<T> {
  return (await send<T>(path, init)).data
}

export const json = (method: string, body?: unknown, ifMatch?: string | null): RequestInit => ({
  method,
  body: body === undefined ? undefined : JSON.stringify(body),
  headers: ifMatch ? { 'If-Match': ifMatch } : undefined,
})

export const etagOf = (version: number) => `"${version}"`

export interface Paged<T> {
  items: T[]
  page: number
  pageSize: number
  total: number
}
