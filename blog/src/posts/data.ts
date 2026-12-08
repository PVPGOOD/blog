import { reactive } from 'vue'
import type { Post } from '@/types'
import { estimateReadingTime } from '@/utils/content'
import { fetchPosts as apiFetchPosts } from '@/api/client'

/* 系列专题由后台「首页与资料」维护，见 site/profile.ts 中的 site.series */

/* ============== 文章数据：从后端 API 拉取 ============== */

/**
 * 全局响应式文章列表。
 * - 启动时为空数组
 * - main.ts 在挂载 App 前会 await loadPosts() 一次
 * - 后续刷新 / 发文成功后可再次调用 loadPosts()
 */
export const posts = reactive<Post[]>([])

/** 加载状态，便于视图判断 */
export const postsState = reactive({
  loaded: false,
  loading: false,
  error: '' as string,
})

/**
 * 从后端拉取文章列表，覆盖 posts。
 * 按 publishedAt | createdAt 倒序。
 */
export async function loadPosts(): Promise<void> {
  postsState.loading = true
  postsState.error = ''
  try {
    const items = await apiFetchPosts({ pageSize: 100 })
    const mapped: Post[] = items.map((p) => ({
      slug: p.slug,
      title: p.title,
      subtitle: p.subtitle ?? undefined,
      description: p.description,
      date: (p.publishedAt ?? p.updatedAt ?? new Date().toISOString()).slice(0, 10),
      updated: p.updatedAt?.slice(0, 10),
      tags: p.tags ?? [],
      category: p.category ?? undefined,
      featured: p.featured,
      readingTime: p.readingTimeMinutes || estimateReadingTime(''),
      coverImageUrl: p.coverImageUrl ?? undefined,
      viewCount: p.viewCount,
      content: '', // 列表不带正文，详情页另行拉
    }))
    posts.splice(0, posts.length, ...mapped)
    posts.sort((a, b) => +new Date(b.date) - +new Date(a.date))
    postsState.loaded = true
  } catch (e) {
    postsState.error = (e as Error).message || '加载文章失败'
  } finally {
    postsState.loading = false
  }
}

/* ============== 同步查询（基于已加载的 posts） ============== */

export function getPostBySlug(slug: string): Post | undefined {
  return posts.find((p) => p.slug === slug)
}

export function getAllTags(): { name: string; count: number }[] {
  const map = new Map<string, number>()
  posts.forEach((p) => p.tags.forEach((t) => map.set(t, (map.get(t) ?? 0) + 1)))
  return [...map.entries()]
    .map(([name, count]) => ({ name, count }))
    .sort((a, b) => b.count - a.count)
}

export function getRecentPosts(n = 5): Post[] {
  const sortedByUpdate = [...posts].sort((a, b) => {
    const da = +new Date(a.updated || a.date)
    const db = +new Date(b.updated || b.date)
    return db - da
  })
  return sortedByUpdate.slice(0, n)
}

export function getPostsByTag(tag: string): Post[] {
  return posts.filter((p) => p.tags.includes(tag))
}

export function getPostsBySeries(key: string): Post[] {
  return posts.filter((p) => p.category === key)
}
