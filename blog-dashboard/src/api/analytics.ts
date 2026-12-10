/* 流量分析与爬虫抓取 */
import { request } from './http'

/* ============== 流量分析 ============== */

export interface AnalyticsOverview {
  days: number
  totalViews: number
  uniqueViews: number
  uniqueVisitors: number
  uniqueIps?: number
  botViews: number
  sources: { type: string; count: number }[]
  devices: { device: string; count: number }[]
}
export interface AnalyticsTimelinePoint { date: string; views: number; repeats: number; visitors: number }
export interface AnalyticsTopPost { slug: string; title: string; status: string; publishedAt?: string | null; views: number; repeats: number; visitors: number; crawlerHits?: number; sources?: AnalyticsSource[] }
export interface AnalyticsSource { sourceType: string; sourceName?: string | null; count: number }
export interface AnalyticsReferrer { referrer: string; count: number }
export interface AnalyticsBot { ua: string; count: number }

type KeyCount = { key: string; count: number }

const sourceLabels: Record<string, string> = {
  ai: 'AI 助手', direct: '无来源信息', search: '搜索引擎', social: '社交平台', link: '外部链接', internal: '站内跳转', email: '邮件',
}

export function trafficSourceLabel(type: string, name?: string | null) {
  switch (name?.toLowerCase()) {
    case 'chatgpt': case 'chatgpt.com': case 'www.chatgpt.com': case 'chat.openai.com': return 'ChatGPT'
    case 'gemini': case 'gemini.google.com': return 'Gemini'
    case 'google': case 'google.com': case 'www.google.com': return 'Google'
    default: return name || sourceLabels[type] || type
  }
}

export async function fetchAnalyticsOverview(days = 30): Promise<AnalyticsOverview> {
  const o = await request<Omit<AnalyticsOverview, 'sources' | 'devices'> & { sources: KeyCount[]; devices: KeyCount[] }>(`/api/admin/analytics/overview?days=${days}`)
  return { ...o, sources: o.sources.map((s) => ({ type: s.key, count: s.count })), devices: o.devices.map((d) => ({ device: d.key, count: d.count })) }
}
export const fetchAnalyticsTimeline = (days = 30) => request<AnalyticsTimelinePoint[]>(`/api/admin/analytics/timeline?days=${days}`)
export async function fetchAnalyticsTopPosts(days = 30, limit = 10): Promise<AnalyticsTopPost[]> {
  const rows = await request<Omit<AnalyticsTopPost, 'status'>[]>(`/api/admin/analytics/top-posts?days=${days}&limit=${limit}`)
  return rows.map((r) => ({ ...r, status: 'published' }))
}
export const fetchAnalyticsSources = (days = 30, limit = 30) => request<AnalyticsSource[]>(`/api/admin/analytics/sources?days=${days}&limit=${limit}`)
export async function fetchAnalyticsReferrers(days = 30, limit = 30): Promise<AnalyticsReferrer[]> {
  return (await request<KeyCount[]>(`/api/admin/analytics/referrers?days=${days}&limit=${limit}`)).map((r) => ({ referrer: r.key, count: r.count }))
}
export async function fetchAnalyticsBots(days = 30, limit = 20): Promise<AnalyticsBot[]> {
  return (await request<KeyCount[]>(`/api/admin/analytics/bots?days=${days}&limit=${limit}`)).map((b) => ({ ua: b.key, count: b.count }))
}

/* ============== 爬虫抓取（服务端识别：搜索引擎、AI、社交预览、SEO 工具） ============== */

export type CrawlerCategory = 'search' | 'ai' | 'social' | 'seo' | 'other'

export interface CrawlerStat { crawler: string; category: CrawlerCategory | 'tool'; hits: number; errors: number; paths: number; lastSeen: string }
export interface CrawlerDay { date: string; search: number; ai: number; social: number; seo: number; other: number }
export interface CrawlerPath { path: string; hits: number; crawlers: number; lastStatus: number }
export interface CrawlerHit { crawler: string; category: CrawlerCategory; path: string; status: number; at: string }
export interface CrawlerReport {
  days: number
  totalHits: number
  crawlers: CrawlerStat[]
  timeline: CrawlerDay[]
  topPaths: CrawlerPath[]
  topPostPaths?: CrawlerPath[]
  recent: CrawlerHit[]
  httpTools?: CrawlerStat[]
}

export const fetchCrawlerReport = (days = 30) => request<CrawlerReport>(`/api/admin/analytics/crawlers?days=${days}`)

interface AnalyticsIp {
  ip: string
  uniqueViews: number
  repeats: number
  lastSeen: string
  userAgents: string[]
  latestPath?: string | null
  latestSourceType?: string | null
  latestSourceName?: string | null
  latestUserAgent?: string | null
}

export const fetchAnalyticsVisitIps = (days: number, page: number) =>
  request<{ entries: AnalyticsIp[]; hasMore: boolean }>(`/api/admin/analytics/visit-ips?days=${days}&page=${page}`)
