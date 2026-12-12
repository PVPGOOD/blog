/**
 * 前台（公开站点）与 Blog.Api 通信的客户端。后台接口在 blog-dashboard 中。
 *
 * BASE 解析：
 *   1. 设置了 VITE_API_BASE → 绝对地址（生产，跨源但同站点，Cookie 可用）
 *   2. 否则为空 → 同源相对路径，开发期由 vite 代理转发到后端
 *
 * 错误统一为 ApiError，来源于后端的 ProblemDetails：
 *   - code：<模块>.<代码>，例如 moderation.rejected
 *   - fieldErrors：校验失败时的字段级错误
 *   - 428 human-check.required：调用 registerHumanCheckHandler 注册的处理器获取令牌后自动重试一次
 *   - 429：retryAfterSec
 */

import { observeBackendFailure, observeBackendResponse } from './contract'

export const API_BASE = (import.meta.env.VITE_API_BASE ?? '').replace(/\/$/, '')
const BASE = API_BASE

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

interface ProblemBody {
  code?: string
  detail?: string
  errors?: Record<string, string[]>
  retryAfterSeconds?: number
  provider?: string
  siteKey?: string
}

export interface HumanChallenge {
  provider: string
  siteKey?: string
}

/** 返回人机验证令牌；返回 null 表示用户取消。 */
type HumanCheckHandler = (challenge: HumanChallenge) => Promise<string | null>
let humanCheckHandler: HumanCheckHandler | null = null
/**
 * 注册人机验证处理（后端返回 428 human-check.* 时调用，拿到 token 后自动重试请求）。
 * 后端 HumanCheck 默认关闭，前台还没有接入验证界面；开启验证码前在这里注册。
 * @public
 */
export function registerHumanCheckHandler(fn: HumanCheckHandler) {
  humanCheckHandler = fn
}

const CODE_MESSAGES: Record<string, string> = {
  'moderation.rejected': '内容未通过审核，请修改后再提交',
  'rate-limit.exceeded': '操作太频繁，请稍后再试',
  'human-check.required': '需要完成人机验证',
  'human-check.failed': '人机验证失败，请重试',
  'comments.guest-name-required': '请填写昵称',
  'comments.invalid-email': '邮箱格式不正确',
  'comments.invalid-website': '网址需以 http(s):// 开头',
  'comments.post-not-published': '文章不存在或未发布',
  'comments.not-owner': '只能删除自己的评论',
  'comments.closed': '此讨论区暂时关闭',
  'links.apply-disabled': '友链申请暂未开放',
  'links.duplicate-url': '这个网址已经提交过了',
  'content.post-not-found': '文章不存在或未发布',
  'content.post-deleted': '文章已被删除',
  'auth.unauthenticated': '未登录或登录已过期',
}

const FIELD_NAMES: Record<string, string> = {
  contentMd: '内容',
  guestName: '昵称',
  guestEmail: '邮箱',
  guestWebsite: '网址',
  name: '名称',
  url: '网址',
  description: '介绍',
  avatarUrl: '头像',
  contactEmail: '联系邮箱',
  message: '留言',
}

export function formatApiError(e: unknown, fallback = '请求失败'): string {
  if (e instanceof ApiError) {
    if (e.status === 0) return e.message || '网络异常，请检查连接'
    if (e.code === 'rate-limit.exceeded' && e.retryAfterSec) return `操作太频繁，请 ${e.retryAfterSec} 秒后再试`
    if (e.fieldErrors) {
      const [field, messages] = Object.entries(e.fieldErrors)[0] ?? []
      if (field !== undefined) return `${FIELD_NAMES[field] ?? field}：${messages?.[0] ?? '格式不正确'}`
    }
    if (e.code && CODE_MESSAGES[e.code]) return CODE_MESSAGES[e.code]
    if (e.status === 404) return '资源不存在'
    return e.message || fallback
  }
  if (e instanceof Error) return e.message || fallback
  return fallback
}

async function request<T>(path: string, init: RequestInit = {}, humanToken?: string): Promise<T> {
  const headers = new Headers(init.headers)
  if (init.body && !headers.has('Content-Type')) headers.set('Content-Type', 'application/json')
  if (humanToken) headers.set('X-Human-Token', humanToken)

  let res: Response
  try {
    res = await fetch(`${BASE}${path}`, { ...init, headers, credentials: 'include' })
    // 每次请求后端都核对 X-Api-Version 与前端写死的可接受范围（见 contract.ts）
    observeBackendResponse(res)
  } catch (e) {
    observeBackendFailure(e)
    throw new ApiError(0, `网络异常：${(e as Error).message}`, null)
  }

  if (res.status === 204) return undefined as T

  const text = await res.text()
  let body: unknown = null
  if (text) {
    try { body = JSON.parse(text) } catch { body = text }
  }

  if (res.ok) return body as T

  const problem = (body && typeof body === 'object' ? body : {}) as ProblemBody

  if (res.status === 428 && problem.code?.startsWith('human-check.') && humanCheckHandler && !humanToken) {
    const token = await humanCheckHandler({ provider: problem.provider ?? 'unknown', siteKey: problem.siteKey })
    if (token) return request<T>(path, init, token)
  }

  const retryHeader = Number.parseInt(res.headers.get('Retry-After') ?? '', 10)
  throw new ApiError(res.status, problem.detail ?? `HTTP ${res.status}`, body, {
    code: problem.code,
    fieldErrors: problem.errors && Object.keys(problem.errors).length ? problem.errors : undefined,
    retryAfterSec: problem.retryAfterSeconds ?? (Number.isNaN(retryHeader) ? undefined : retryHeader),
  })
}

export interface Paged<T> {
  items: T[]
  page: number
  pageSize: number
  total: number
}

/* ============== 当前用户（在后台登录后，前台可识别站长身份） ============== */

export interface ApiUser {
  id: string
  username: string
  email: string
  avatarUrl?: string | null
  roles: string[]
  permissions: string[]
}


/* ============== 文章 ============== */

interface PostListItemDto {
  id: string
  slug: string
  title: string
  subtitle?: string | null
  summary: string
  category?: string | null
  tags: string[]
  featured: boolean
  readingMinutes: number
  characterCount?: number
  coverImageUrl?: string | null
  publishedAt?: string | null
  updatedAt: string
  viewCount: number
  /** 文章创建时间（front matter 的 created；旧后端没有这个字段） */
  createdAt?: string
}

export interface ApiPostListItem {
  id: string
  slug: string
  title: string
  subtitle?: string | null
  description: string
  category?: string | null
  tags: string[]
  featured: boolean
  readingTimeMinutes: number
  characterCount?: number
  viewCount: number
  coverImageUrl?: string | null
  publishedAt?: string | null
  updatedAt: string
  createdAt?: string
}

export interface ApiPostDetail extends ApiPostListItem {
  contentMd: string
  contentHtml: string
  /** 摘要是从正文开头自动截取的（没写 summary），文章页不在标题下重复显示 */
  summaryIsExcerpt: boolean
}

function toListItem(p: PostListItemDto): ApiPostListItem {
  return {
    id: p.id,
    slug: p.slug,
    title: p.title,
    subtitle: p.subtitle,
    description: p.summary,
    category: p.category,
    tags: p.tags ?? [],
    featured: p.featured,
    readingTimeMinutes: p.readingMinutes,
    characterCount: p.characterCount,
    viewCount: p.viewCount,
    coverImageUrl: p.coverImageUrl,
    publishedAt: p.publishedAt,
    updatedAt: p.updatedAt,
    createdAt: p.createdAt,
  }
}

export interface FetchPostsParams {
  q?: string
  category?: string
  tag?: string
  featured?: boolean
  sort?: string
  page?: number
  pageSize?: number
}

export async function fetchPostsPage(params: FetchPostsParams = {}): Promise<Paged<ApiPostListItem>> {
  const usp = new URLSearchParams()
  for (const [key, value] of Object.entries(params)) {
    if (value !== undefined && value !== '') usp.set(key, String(value))
  }
  const qs = usp.toString()
  const res = await request<Paged<PostListItemDto>>(`/api/posts${qs ? `?${qs}` : ''}`)
  return { ...res, items: res.items.map(toListItem) }
}

export async function fetchPosts(params: FetchPostsParams = {}): Promise<ApiPostListItem[]> {
  return (await fetchPostsPage(params)).items
}

/** 旧 slug 由后端 301 到新地址，fetch 自动跟随；返回的 slug 可能与请求的不同。 */
export async function fetchPostDetail(slug: string): Promise<ApiPostDetail> {
  const res = await request<{ post: PostListItemDto; contentMd: string; contentHtml: string; summaryIsExcerpt?: boolean }>(`/api/posts/${encodeURIComponent(slug)}`)
  return { ...toListItem(res.post), contentMd: res.contentMd, contentHtml: res.contentHtml, summaryIsExcerpt: res.summaryIsExcerpt ?? false }
}

/* ============== 评论 / 留言板 ============== */

interface CommentViewDto {
  id: string
  scope: string
  parentId?: string | null
  threadRootId: string
  authorName: string
  authorAvatarUrl?: string | null
  authorWebsite?: string | null
  isRegistered: boolean
  isSiteAuthor: boolean
  contentHtml: string
  likeCount: number
  dislikeCount: number
  myVote: 'none' | 'like' | 'dislike'
  canDelete: boolean
  isDeleted: boolean
  isPending: boolean
  createdAt: string
}

export interface ApiComment {
  id: string
  scope: string
  parentId?: string | null
  threadRootId: string
  authorName: string
  authorAvatarUrl?: string | null
  authorWebsite?: string | null
  isRegistered: boolean
  isAuthor: boolean
  /** 公开接口不返回 Markdown 源码，只返回服务端渲染并清洗过的 HTML */
  contentMd: string
  contentHtml: string
  likeCount: number
  dislikeCount: number
  myVote?: 'like' | 'dislike' | null
  canDelete: boolean
  isDeleted: boolean
  /** 待审核：只有作者本人能看到 */
  isPending: boolean
  createdAt: string
}

function toComment(c: CommentViewDto): ApiComment {
  return {
    id: c.id,
    scope: c.scope,
    parentId: c.parentId,
    threadRootId: c.threadRootId,
    authorName: c.authorName,
    authorAvatarUrl: c.authorAvatarUrl,
    authorWebsite: c.authorWebsite,
    isRegistered: c.isRegistered,
    isAuthor: c.isSiteAuthor,
    contentMd: '',
    contentHtml: c.contentHtml,
    likeCount: c.likeCount,
    dislikeCount: c.dislikeCount,
    myVote: c.myVote === 'none' ? null : c.myVote,
    canDelete: c.canDelete,
    isDeleted: c.isDeleted,
    isPending: c.isPending,
    createdAt: c.createdAt,
  }
}

export async function fetchComments(scope: string): Promise<{ total: number; items: ApiComment[] }> {
  const res = await request<{ total: number; items: CommentViewDto[] }>(`/api/comments?scope=${encodeURIComponent(scope)}`)
  return { total: res.total, items: res.items.map(toComment) }
}

export interface CreateCommentBody {
  scope: string
  parentId?: string | null
  guestName?: string
  guestEmail?: string
  guestWebsite?: string
  contentMd: string
}

export async function createComment(body: CreateCommentBody): Promise<ApiComment> {
  return toComment(await request<CommentViewDto>('/api/comments', { method: 'POST', body: JSON.stringify(body) }))
}

export function deleteComment(id: string) {
  return request<void>(`/api/comments/${id}`, { method: 'DELETE' })
}

export async function voteComment(id: string, vote: 'like' | 'dislike' | 'none') {
  const res = await request<{ likeCount: number; dislikeCount: number; myVote: 'none' | 'like' | 'dislike' }>(
    `/api/comments/${id}/votes`,
    { method: 'POST', body: JSON.stringify({ vote }) },
  )
  return { likeCount: res.likeCount, dislikeCount: res.dislikeCount, myVote: res.myVote === 'none' ? null : res.myVote }
}

/* ============== 友链 ============== */

export interface ApiLink {
  id: string
  name: string
  url: string
  description?: string | null
  avatarUrl?: string | null
  groupId?: string | null
  sortOrder: number
  /** follow / nofollow / sponsored / ugc（Google、Bing 链接标注规范） */
  rel?: string
}

/** 友链 <a> 的 rel：始终 noopener（不带 noreferrer，对方统计里能看到来源），非 follow 时追加 nofollow / sponsored / ugc */
export function friendLinkRel(rel?: string | null): string {
  return rel && rel !== 'follow' && ['nofollow', 'sponsored', 'ugc'].includes(rel) ? `noopener ${rel}` : 'noopener'
}

export interface LinkGroupDto {
  id: string
  name: string
  description?: string | null
  coverImageUrl?: string | null
  sortOrder: number
  linkCount: number
}

export interface LinksDirectory {
  groups: LinkGroupDto[]
  links: ApiLink[]
  /** 是否接受友链申请：由后端（后台友链页的开关）决定；关闭时申请接口也会拒绝 */
  applyEnabled: boolean
}

/** 每次进入友链页都重新获取，站长修改开关后访客不需要刷新整个站点 */
export const fetchLinksDirectory = () => request<LinksDirectory>('/api/links')

export interface ApplyLinkBody {
  name: string
  url: string
  description?: string
  avatarUrl?: string
  contactEmail?: string
  message?: string
}

export function applyLink(body: ApplyLinkBody) {
  const { name, url, description, avatarUrl, contactEmail, message } = body
  return request<{ id: string; status: string }>('/api/links/applications', {
    method: 'POST',
    body: JSON.stringify({ name, url, description, avatarUrl, contactEmail, message }),
  })
}

/* ============== 站点信息 / 单页 ============== */

export interface SiteInfoDto {
  siteUrl: string
  siteTitle: string
  siteDescription: string
  authorName: string
  authorUrl?: string | null
  locale: string
  rssEnabled: boolean
}

export const fetchSiteInfo = () => request<SiteInfoDto>('/api/site/info')

/** 站点资料：首页标语、社交链接、系列等，在后台「首页与资料」编辑 */
export interface SiteProfileDto {
  avatarUrl?: string | null
  heroTitle: string
  heroSubtitle: string
  commentsEnabled?: boolean
  guestbookEnabled?: boolean
  socialLinks: { name: string; url: string; icon: string }[]
  seriesTitle: string
  seriesSubtitle: string
  series: { category: string; name: string; description: string }[]
  aboutSubtitle: string
  footerNote?: string | null
  /** 页面标题与简介（与 SEO 同源），键见后端 SitePageKeys */
  pages: { key: string; title: string; intro: string; seoDescription?: string | null }[]
  /** 说明类文字块，contentHtml 由后端安全渲染 */
  blocks: { key: string; contentMd: string; contentHtml: string }[]
  postsPerPage: number
}

export const fetchSiteProfile = () => request<SiteProfileDto>('/api/site/profile')

export interface PageDto {
  key: string
  title: string
  contentMd: string
  contentHtml: string
  updatedAt: string
}

export const fetchPage = (key: string) => request<PageDto>(`/api/pages/${encodeURIComponent(key)}`)

/* ============== SEO ============== */

export interface SeoMetaTag {
  name?: string | null
  property?: string | null
  content: string
}

export interface SeoLinkTag {
  rel: string
  href: string
  type?: string | null
  title?: string | null
}

export interface SeoDocument {
  kind: 'document' | 'redirect' | 'notFound' | 'gone'
  statusCode: number
  path: string
  location?: string | null
  title: string
  description: string
  canonical?: string | null
  robots: string
  meta: SeoMetaTag[]
  links: SeoLinkTag[]
  jsonLd: object[]
  lastModified?: string | null
}

export function resolveSeo(path: string, q?: string) {
  const usp = new URLSearchParams({ path })
  if (q) usp.set('q', q)
  return request<SeoDocument>(`/api/seo/resolve?${usp.toString()}`)
}

/* ============== 访问上报 ============== */

export const PAGE_VIEW_ENDPOINT = `${BASE}/api/analytics/page-views`
