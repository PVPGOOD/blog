import { reactive } from 'vue'
import { fetchSiteInfo, fetchSiteProfile, type SiteInfoDto, type SiteProfileDto } from '@/api/client'
import type { SocialLink } from '@/types'
import { DEFAULT_INFO, DEFAULT_PROFILE } from './defaults'

/**
 * 站点展示信息的唯一来源，全部在后台编辑：
 *
 *   站点标题 / 作者 / 描述                          ← GET /api/site/info    （后台「首页与资料」/「SEO」）
 *   头像 / 标语 / 社交链接 / 系列 / 页脚             ← GET /api/site/profile （后台「首页与资料」）
 *   各页面标题与简介 / 说明文字 / 每页文章数          ← GET /api/site/profile （后台「页面文案」）
 *
 * 取值顺序：本地缓存（上次成功加载的结果）→ 离线默认值（defaults.ts）。
 * 加载成功后写回缓存，所以后端维护期间维护页仍能显示最新的头像、名称和联系方式。
 */

export type PageKey =
  | 'posts' | 'categories' | 'tags' | 'archives' | 'guestbook' | 'links' | 'not-found' | 'post-thanks' | 'maintenance'

export type BlockKey = 'comment-guidelines' | 'guestbook-guidelines' | 'link-apply' | 'post-license' | 'maintenance-contact'

export interface Series {
  /** 与文章 category 对应 */
  key: string
  name: string
  description: string
}

export interface PageText {
  title: string
  intro: string
  seoDescription: string | null
}

const CACHE_KEY = 'site-profile-v1'
const SOCIAL_ICONS = new Set<SocialLink['icon']>(['github', 'twitter', 'linkedin', 'mail', 'rss', 'globe', 'link', 'message'])

interface CachedSite {
  info: Pick<SiteInfoDto, 'siteTitle' | 'authorName' | 'siteDescription'>
  profile: SiteProfileDto
}

function readCache(): CachedSite | null {
  try {
    const raw = localStorage.getItem(CACHE_KEY)
    return raw ? (JSON.parse(raw) as CachedSite) : null
  } catch {
    return null
  }
}

function writeCache(value: CachedSite) {
  try {
    localStorage.setItem(CACHE_KEY, JSON.stringify(value))
  } catch {
    /* 隐私模式等情况下忽略 */
  }
}

const cached = readCache()

export const site = reactive({
  title: '',
  author: '',
  description: '',
  avatar: '',
  heroTitle: '',
  heroSubtitle: '',
  commentsEnabled: false,
  guestbookEnabled: null as boolean | null,
  socialLinks: [] as SocialLink[],
  series: [] as Series[],
  aboutSubtitle: '',
  footerNote: null as string | null,
  pages: {} as Record<string, PageText>,
  blocks: {} as Record<string, string>,
  postsPerPage: 6,
  /** 是否已有可信数据（缓存或接口），没有时启动会稍等接口 */
  hasData: cached !== null,
})

function applyInfo(info: CachedSite['info']) {
  site.title = info.siteTitle || DEFAULT_INFO.siteTitle
  site.author = info.authorName || DEFAULT_INFO.authorName
  site.description = info.siteDescription || DEFAULT_INFO.siteDescription
}

function applyProfile(p: SiteProfileDto) {
  site.avatar = p.avatarUrl || DEFAULT_PROFILE.avatarUrl || '/avatar.jpg'
  site.heroTitle = p.heroTitle
  site.heroSubtitle = p.heroSubtitle
  site.socialLinks = p.socialLinks.map((l) => ({
    name: l.name,
    href: l.url,
    icon: SOCIAL_ICONS.has(l.icon as SocialLink['icon']) ? (l.icon as SocialLink['icon']) : 'link',
  }))
  site.series = p.series.map((s) => ({ key: s.category, name: s.name || s.category, description: s.description }))
  site.aboutSubtitle = p.aboutSubtitle
  site.footerNote = p.footerNote ?? null

  // 旧缓存或旧接口可能缺少某些键：逐键用默认值补齐
  const pages: Record<string, PageText> = {}
  for (const d of DEFAULT_PROFILE.pages) {
    const found = p.pages?.find((x) => x.key === d.key) ?? d
    pages[d.key] = { title: found.title, intro: found.intro, seoDescription: found.seoDescription ?? null }
  }
  site.pages = pages

  const blocks: Record<string, string> = {}
  for (const d of DEFAULT_PROFILE.blocks) blocks[d.key] = (p.blocks?.find((x) => x.key === d.key) ?? d).contentHtml
  site.blocks = blocks

  site.postsPerPage = p.postsPerPage > 0 ? p.postsPerPage : DEFAULT_PROFILE.postsPerPage
}

applyInfo(cached?.info ?? DEFAULT_INFO)
applyProfile(cached?.profile ?? DEFAULT_PROFILE)

/** 页面标题与简介；简介 / 描述中的 {site} 替换为站点名称，{count} 替换为传入的数量 */
export function pageText(key: PageKey, vars: { count?: number } = {}): PageText {
  const page = site.pages[key] ?? { title: key, intro: '', seoDescription: null }
  const fill = (text: string) =>
    text.split('{site}').join(site.title).split('{count}').join(vars.count === undefined ? '' : String(vars.count))
  return { title: page.title, intro: fill(page.intro), seoDescription: page.seoDescription ? fill(page.seoDescription) : null }
}

/** 说明文字块的 HTML（后端已按评论规则安全渲染，可直接 v-html） */
export function blockHtml(key: BlockKey): string {
  return site.blocks[key] ?? ''
}

export async function loadSite(): Promise<void> {
  const [info, profile] = await Promise.allSettled([fetchSiteInfo(), fetchSiteProfile()])
  const next: CachedSite = readCache() ?? { info: DEFAULT_INFO, profile: DEFAULT_PROFILE }

  if (info.status === 'fulfilled') {
    const { siteTitle, authorName, siteDescription } = info.value
    next.info = { siteTitle, authorName, siteDescription }
    applyInfo(next.info)
  }
  if (profile.status === 'fulfilled') {
    next.profile = profile.value
    applyProfile(profile.value)
    site.commentsEnabled = profile.value.commentsEnabled ?? true
    site.guestbookEnabled = profile.value.guestbookEnabled ?? true
  } else {
    site.commentsEnabled = false
    site.guestbookEnabled = false
  }
  if (info.status === 'fulfilled' || profile.status === 'fulfilled') {
    writeCache(next)
    site.hasData = true
  }
}
