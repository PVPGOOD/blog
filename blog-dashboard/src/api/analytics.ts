/* 流量分析与爬虫抓取 */
import { request } from './http'

/* ============== 流量分析 ============== */

export interface AnalyticsOverview {
  days: number
  totalViews: number
  uniqueViews: number
  uniqueVisitors: number
  botViews: number
  sources: { type: string; count: number }[]
  devices: { device: string; count: number }[]
}
export interface AnalyticsTimelinePoint { date: string; views: number; repeats: number; visitors: number }
export interface AnalyticsTopPost { slug: string; title: string; status: string; publishedAt?: string | null; views: number; repeats: number; visitors: number }
export interface AnalyticsSource { sourceType: string; sourceName?: string | null; count: number }
export interface AnalyticsReferrer { referrer: string; count: number }
export interface AnalyticsBot { ua: string; count: number }

type KeyCount = { key: string; count: number }

export async function fetchAnalyticsOverview(days = 30): Promise<AnalyticsOverview> {
  const o = await request<Omit<AnalyticsOverview, 'sources' | 'devices'> & { sources: KeyCount[]; devices: KeyCount[] }>(`/api/admin/analytics/overview?days=${days}`)
  return { ...o, sources: o.sources.map((s) => ({ type: s.key, count: s.count })), devices: o.devices.map((d) => ({ device: d.key, count: d.count })) }
}
export const fetchAnalyticsTimeline = (days = 30) => request<AnalyticsTimelinePoint[]>(`/api/admin/analytics/timeline?days=${days}`)
export async function fetchAnalyticsTopPosts(days = 30, limit = 10): Promise<AnalyticsTopPost[]> {
  const rows = await request<Array<{ slug: string; title: string; views: number; repeats: number; visitors: number }>>(`/api/admin/analytics/top-posts?days=${days}&limit=${limit}`)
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

export interface CrawlerStat { crawler: string; category: CrawlerCategory; hits: number; errors: number; paths: number; lastSeen: string }
export interface CrawlerDay { date: string; search: number; ai: number; social: number; seo: number; other: number }
export interface CrawlerPath { path: string; hits: number; crawlers: number; lastStatus: number }
export interface CrawlerHit { crawler: string; category: CrawlerCategory; path: string; status: number; at: string }
export interface CrawlerReport {
  days: number
  totalHits: number
  crawlers: CrawlerStat[]
  timeline: CrawlerDay[]
  topPaths: CrawlerPath[]
  recent: CrawlerHit[]
}

export const fetchCrawlerReport = (days = 30) => request<CrawlerReport>(`/api/admin/analytics/crawlers?days=${days}`)
