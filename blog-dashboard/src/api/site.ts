/* 站点设置与站点资料 */
import { etagOf, json, request } from './http'

/* ============== 站点设置 ============== */

export interface SiteSettingsDto {
  siteUrl: string
  siteTitle: string
  siteDescription: string
  titleTemplate: string
  defaultOgImage?: string | null
  authorName: string
  authorUrl?: string | null
  locale: string
  twitterHandle?: string | null
  seoEnabled: boolean
  sitemapEnabled: boolean
  rssEnabled: boolean
  rssFullContent: boolean
  googleSiteVerification?: string | null
  bingSiteVerification?: string | null
  indexNowKey?: string | null
  updatedAt: string
  version: number
}

export const fetchSiteSettings = () => request<SiteSettingsDto>('/api/admin/site/settings')

/** 局部更新：以当前设置为底合并后整体提交，并携带版本号做并发控制。 */
export async function updateSiteSettings(patch: Partial<Omit<SiteSettingsDto, 'updatedAt' | 'version'>>, version?: number) {
  const current = await fetchSiteSettings()
  const { updatedAt: _u, version: currentVersion, ...rest } = current
  return request<SiteSettingsDto>('/api/admin/site/settings', json('PUT', { ...rest, ...patch }, etagOf(version ?? currentVersion)))
}

/* ============== 站点资料（首页标语、社交链接、系列…） ============== */

export const SOCIAL_ICONS = ['github', 'twitter', 'linkedin', 'mail', 'rss', 'globe', 'link', 'message'] as const
export type SocialIcon = (typeof SOCIAL_ICONS)[number]

export interface SocialLinkItem {
  name: string
  url: string
  icon: SocialIcon
}

export interface SeriesItem {
  category: string
  name: string
  description: string
}

export interface SiteProfileDto {
  avatarUrl: string | null
  heroTitle: string
  heroSubtitle: string
  socialLinks: SocialLinkItem[]
  seriesTitle: string
  seriesSubtitle: string
  series: SeriesItem[]
  aboutSubtitle: string
  footerNote: string | null
  pages: PageCopy[]
  blocks: TextBlock[]
  postsPerPage: number
  commentsEnabled?: boolean
  guestbookEnabled?: boolean
  updatedAt: string
  version: number
}

/** 页面标题 / 简介 / SEO 描述；简介与描述可用 {site}、{count} 占位符 */
export interface PageCopy {
  key: string
  title: string
  intro: string
  seoDescription: string | null
}

export interface TextBlock {
  key: string
  contentMd: string
  contentHtml: string
}

/** 页面文案与说明文字按键合并保存：不传（或只传部分键）时后端保留其余内容 */
export type SiteProfileInput = Omit<SiteProfileDto, 'updatedAt' | 'version' | 'pages' | 'blocks' | 'postsPerPage'> & {
  pages?: PageCopy[]
  blocks?: { key: string; contentMd: string }[]
  postsPerPage?: number
}

/** 从资料视图取出「首页与资料」部分的可提交字段 */
export function profileBasics(p: SiteProfileDto): SiteProfileInput {
  return {
    avatarUrl: p.avatarUrl, heroTitle: p.heroTitle, heroSubtitle: p.heroSubtitle,
    socialLinks: p.socialLinks.map((l) => ({ ...l })), seriesTitle: p.seriesTitle, seriesSubtitle: p.seriesSubtitle,
    series: p.series.map((s) => ({ ...s })), aboutSubtitle: p.aboutSubtitle, footerNote: p.footerNote,
    commentsEnabled: p.commentsEnabled, guestbookEnabled: p.guestbookEnabled,
  }
}

export const fetchSiteProfile = () => request<SiteProfileDto>('/api/admin/site/profile')

export const updateSiteProfile = (input: SiteProfileInput, version: number) =>
  request<SiteProfileDto>('/api/admin/site/profile', json('PUT', input, etagOf(version)))
