import { computed } from 'vue'
import type { Post } from '@/types'
import { posts, getPostsBySeries } from '@/posts/data'
import { site } from '@/site/profile'

export function useHome() {
  const seriesEntries = computed(() =>
    site.series.map((item) => ({
      ...item,
      count: getPostsBySeries(item.key).length,
    }))
  )

  const latestPosts = computed<Post[]>(() =>
    [...posts]
      .sort((a, b) => +new Date(b.date) - +new Date(a.date))
      .slice(0, 6)
  )

  const leadPost = computed(() => latestPosts.value[0])
  const morePosts = computed(() => latestPosts.value.slice(1, 5))

  return { seriesEntries, leadPost, morePosts }
}
