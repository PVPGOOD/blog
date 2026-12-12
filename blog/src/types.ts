export interface Post {
  slug: string
  title: string
  /** 副标题（一句话点睛） */
  subtitle?: string
  description: string
  /** description 是从正文开头自动截取的 */
  descriptionIsExcerpt?: boolean
  date: string // ISO date
  /** 最后修改时间（ISO，列表里只到日期，文章页带时间） */
  updated?: string
  /** 创建时间（ISO，文章页） */
  created?: string
  tags: string[]
  category?: string
  featured?: boolean
  readingTime?: number
  characterCount?: number
  /** 封面图 URL */
  coverImageUrl?: string
  /** 累计浏览次数（公共列表 API 返回） */
  viewCount?: number
  content: string // markdown
}

export interface SocialLink {
  name: string
  href: string
  icon: 'github' | 'twitter' | 'linkedin' | 'mail' | 'rss' | 'globe' | 'link' | 'message'
}
