/* 文章（来自内容仓库，只读）、分类、单页与内容仓库 */
import { ApiError, etagOf, json, type Paged, request } from './http'
import type { PreviewPost } from '@blog/common'

/* ============== 文章（来自内容仓库，只读） ============== */

/**
 * 文章状态由内容仓库推导：draft（草稿）/ scheduled（date 在未来）/ published / removed（文件已删除，公开访问 410）。
 * 被锁定（紧急下线）的文章保留推导出的状态，但对公开不可见。
 */
export type PostStatus = 'draft' | 'scheduled' | 'published' | 'removed'

export interface SeoOverrides {
  seoTitle?: string | null
  seoDescription?: string | null
  ogImage?: string | null
  canonicalOverride?: string | null
  noIndex: boolean
}

/** 文章在内容仓库中的来源：文件路径、最后同步的提交 */
export interface PostSource {
  path: string
  commit: string
  syncedAt: string
}

export interface PostLock {
  lockedAt: string
  reason?: string | null
}

export interface AdminPostSummary {
  id: string
  slug: string
  status: PostStatus
  title: string
  category?: string | null
  tags: string[]
  featured: boolean
  publishAt?: string | null
  publishedAt?: string | null
  updatedAt: string
  source: PostSource
  lock?: PostLock | null
}

export interface AdminPostDetail {
  post: AdminPostSummary
  subtitle?: string | null
  summary: string
  contentMd: string
  contentHtml: string
  coverImageUrl?: string | null
  seo: SeoOverrides
  redirectFrom: string[]
  readingMinutes: number
}

export function fetchAdminPosts(params: { status?: PostStatus; q?: string; sort?: string; page?: number; pageSize?: number } = {}) {
  const usp = new URLSearchParams()
  for (const [key, value] of Object.entries(params)) if (value !== undefined && value !== '') usp.set(key, String(value))
  return request<Paged<AdminPostSummary>>(`/api/admin/posts?${usp.toString()}`)
}

export const fetchAdminPost = (id: string) => request<AdminPostDetail>(`/api/admin/posts/${id}`)

export interface ArticleDraft {
  title: string
  path: string
  branch: string
  markdown: string
  revision: string
  upstreamRevision: string
  hasDraft: boolean
  hasChanges: boolean
  canPublish: boolean
  draftBranch: string
  conflict: { original: string; upstream: string } | null
}

export interface ArticleDraftCommit {
  revision: string
  savedAt: string
  message: string
}

const draftUrl = (id: string, path = '', draftBranch = '', query: Record<string, string> = {}) => {
  const params = new URLSearchParams(query)
  if (draftBranch) params.set('draftBranch', draftBranch)
  return `/api/admin/posts/${encodeURIComponent(id)}/draft${path}${params.size ? `?${params}` : ''}`
}

export const fetchArticleDraft = (id: string, branch = '', refresh = true) =>
  request<ArticleDraft>(draftUrl(id, '', branch, refresh ? {} : { refresh: 'false' }))

export const fetchPublishedDraft = (id: string, refresh = false) =>
  request<ArticleDraft>(draftUrl(id, '', '', { published: 'true', refresh: String(refresh) }))

export const fetchDraftBranches = (id: string) => request<string[]>(draftUrl(id, '/branch'))

export const createDraftBranch = (id: string, name: string, upstreamRevision?: string) =>
  request<ArticleDraft>(draftUrl(id, '/branch'), json('POST', { name }, upstreamRevision ? `"${upstreamRevision}"` : null))

export const deleteDraftBranch = (id: string, branch: string, revision: string) =>
  request<boolean>(draftUrl(id, '', branch), json('DELETE', undefined, `"${revision}"`))

export const discardEmptyDraft = (id: string, branch: string, revision: string, keepalive = false) =>
  request<boolean>(draftUrl(id, '', branch, { emptyOnly: 'true' }),
    { ...json('DELETE', undefined, `"${revision}"`), keepalive })

export const fetchDraftHistory = (id: string, branch: string) =>
  request<ArticleDraftCommit[]>(draftUrl(id, '/history', branch))

export const fetchDraftDiff = (id: string, branch: string, revision: string, comparison?: { from: string; to: string }) =>
  request<{ patch: string }>(draftUrl(id, '/diff', branch, comparison), { headers: { 'If-Match': `"${revision}"` } })

export const previewSavedDraft = (id: string, branch: string, revision: string) =>
  request<PreviewPost>(draftUrl(id, '/preview', branch, { revision }))

export const saveArticleDraft = (id: string, branch: string, revision: string, markdown: string, resolveAgainst?: string) =>
  request<ArticleDraft>(draftUrl(id, '', branch), json('PUT', { markdown, resolveAgainst }, `"${revision}"`))

export const previewArticleDraft = (id: string, markdown: string, signal?: AbortSignal) =>
  request<PreviewPost>(`${draftUrl(id)}/preview`, { ...json('POST', { markdown }), signal })

export const stageArticleImage = (id: string, file: File) =>
  request<{ path: string }>(`${draftUrl(id)}/images`, { method: 'POST', headers: { 'Content-Type': 'application/octet-stream' }, body: file })

export const publishArticleDraft = (id: string, branch: string, revision: string) =>
  request<{ commit: string; synced: boolean }>(draftUrl(id, '/publish', branch), json('POST', undefined, `"${revision}"`))

/** 紧急下线：立即对公开不可见，同步时保持下线，直到解除锁定 */
export const lockPost = (id: string, reason?: string) =>
  request<AdminPostSummary>(`/api/admin/posts/${id}/lock`, json('POST', { reason: reason?.trim() || null }))

/** 解除锁定：后端会立即重新同步，状态恢复为仓库中的状态 */
export const unlockPost = (id: string) => request<AdminPostSummary>(`/api/admin/posts/${id}/unlock`, json('POST'))

/* ============== 单页 ============== */

export interface PageDto {
  key: string
  title: string
  contentMd: string
  contentHtml: string
  updatedAt: string
  version?: number
}

/** 管理员读取（不存在时返回空白草稿） */
export async function fetchAdminPage(key: string): Promise<PageDto> {
  try {
    return await request<PageDto>(`/api/admin/pages/${encodeURIComponent(key)}`)
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) return { key, title: '', contentMd: '', contentHtml: '', updatedAt: '' }
    throw e
  }
}

export const upsertPage = (key: string, body: { title: string; contentMd: string }, version?: number) =>
  request<PageDto>(`/api/admin/pages/${encodeURIComponent(key)}`, json('PUT', body, version ? etagOf(version) : null))

/* ============== 分类 ============== */

export interface CategoryStat {
  name: string
  postCount: number
  publishedCount: number
  latestPostAt: string | null
}

export const fetchAdminCategories = () => request<CategoryStat[]>('/api/admin/taxonomy/categories')

/* ============== 内容仓库（Gitea） ============== */

export type SyncTrigger = 'webhook' | 'poll' | 'manual' | 'unlock' | 'connect' | 'lock' | 'schedule'
export type SyncOutcome = 'succeeded' | 'failed' | 'skipped'

/** 同步问题：path 为仓库内文件（仓库级问题为 null），field 为 front matter 字段 */
export interface SyncIssue {
  path: string | null
  field: string | null
  message: string
}

export interface SyncRun {
  id: string
  trigger: SyncTrigger
  outcome: SyncOutcome
  commit: string | null
  startedAt: string
  finishedAt: string
  added: number
  updated: number
  removed: number
  unchanged: number
  errors: SyncIssue[]
  warnings: SyncIssue[]
}

export const GITHUB_REPOSITORY_URL = 'https://github.com'

export interface ContentRepository {
  giteaUrl: string
  owner: string
  name: string
  branch: string
  webUrl: string
  cloneUrl: string
  tokenUser: string
  webhook: { id: number; url: string; lastReceivedAt: string | null } | null
  connectedAt: string
  lastSync: SyncRun | null
}

export interface ConnectRepositoryInput {
  giteaUrl: string
  token: string
  owner?: string
  name: string
  private: boolean
  branch?: string
  webhookBaseUrl?: string
}

export interface ConnectRepositoryResult {
  repository: ContentRepository
  created: boolean
  templateFilesAdded: string[]
  /** 更新到新版本的 Blog 插件文件 */
  templateFilesUpdated: string[]
}

/** 未连接时返回 null */
export async function fetchContentRepository(): Promise<ContentRepository | null> {
  try {
    return await request<ContentRepository>('/api/admin/content/repository')
  } catch (e) {
    if (e instanceof ApiError && e.code === 'content.repository-not-connected') return null
    throw e
  }
}

export const connectContentRepository = (input: ConnectRepositoryInput) =>
  request<ConnectRepositoryResult>('/api/admin/content/repository', json('POST', {
    ...input,
    owner: input.owner?.trim() || null,
    branch: input.branch?.trim() || null,
  }))

export const replaceRepositoryToken = (token: string) =>
  request<ContentRepository>('/api/admin/content/repository/token', json('PUT', { token }))

export const repairRepositoryWebhook = (webhookBaseUrl?: string) =>
  request<ContentRepository>('/api/admin/content/repository/webhook', json('POST', { webhookBaseUrl: webhookBaseUrl?.trim() || null }))

export const applyRepositoryTemplate = () =>
  request<{ filesAdded: string[]; filesUpdated: string[] }>('/api/admin/content/repository/template', json('POST'))

export const disconnectContentRepository = () =>
  request<void>('/api/admin/content/repository', { method: 'DELETE' })

export const fetchSyncRuns = (limit = 20) => request<SyncRun[]>(`/api/admin/content/sync/runs?limit=${limit}`)

export const syncContentNow = () => request<SyncRun>('/api/admin/content/sync', json('POST'))
