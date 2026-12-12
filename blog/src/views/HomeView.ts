import { computed } from 'vue'
import { posts } from '@/posts/data'
import type { Post } from '@/types'

function preview(post: Post): string {
  const description = post.description.trim()
  const title = post.title.trim()
  if (description === title) return ''
  const afterTitle = description.slice(title.length)
  if (!title || !description.startsWith(title) || !/^\s/.test(afterTitle)) return description

  // 自动摘要可能把首个标题和「前言」一起拼进去；仅在标题确实重复时清理。
  return afterTitle.trimStart().replace(/^(?:前言|引言|序言)\s+/, '')
}

export function useHome() {
  const latestPosts = computed(() =>
    [...posts]
      .sort((a, b) => +new Date(b.date) - +new Date(a.date))
      .slice(0, 5)
      .map((post) => ({ ...post, preview: preview(post) }))
  )

  return { latestPosts }
}
