import { computed, ref, watch, type Ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { getPostBySlug, posts } from '@/posts/data'
import { fetchPostDetail, ApiError } from '@/api/client'
import { useToc } from '@/composables/useToc'
import { useReadingProgress } from '@/composables/useReadingProgress'
import { useReaderSettings } from '@/composables/useReaderSettings'
import { useSeo } from '@/composables/useSeo'
import type { Post } from '@/types'

/**
 * PostView 数据装配。head（canonical、OG、JSON-LD）由服务端 SEO 引擎生成，见 useSeo。
 */
export function usePostView(bodyEl: Ref<HTMLElement | null>, preview?: () => Post | undefined) {
  const route = useRoute()
  const router = useRouter()
  const slug = computed(() => route.params.slug as string)

  /** 列表里命中的概要（不含正文）；详情接口返回后用 fullPost 覆盖 */
  const summary = computed(() => getPostBySlug(slug.value))
  const fullPost = ref<Post | null>(null)
  const loading = ref(false)
  const loadError = ref('')

  const post = computed<Post | null>(() => preview ? preview() ?? null : fullPost.value ?? summary.value ?? null)

  const idx = computed(() => posts.findIndex((p) => p.slug === slug.value))
  const prev = computed(() => (idx.value > 0 ? posts[idx.value - 1] : null))
  const next = computed(() =>
    idx.value >= 0 && idx.value < posts.length - 1 ? posts[idx.value + 1] : null
  )

  const source = computed(() => post.value?.content ?? '')

  const { settings } = useReaderSettings()

  const { items, activeId, scrollTo } = useToc({
    rootRef: bodyEl,
    source,
  })

  const { progress, totalWords, readWords } = useReadingProgress({
    rootRef: bodyEl,
    source,
  })

  async function loadDetail(s: string) {
    if (!s) return
    loading.value = true
    loadError.value = ''
    try {
      const detail = await fetchPostDetail(s)
      // 旧 slug 会被后端 301 到新地址：同步替换浏览器地址
      if (detail.slug !== s) {
        await router.replace({ name: 'post', params: { slug: detail.slug } })
        return
      }
      fullPost.value = {
        slug: detail.slug,
        title: detail.title,
        subtitle: detail.subtitle ?? undefined,
        description: detail.description,
        descriptionIsExcerpt: detail.summaryIsExcerpt,
        date: (detail.publishedAt ?? detail.updatedAt).slice(0, 10),
        updated: detail.updatedAt,
        created: detail.createdAt ?? detail.publishedAt ?? undefined,
        tags: detail.tags ?? [],
        category: detail.category ?? undefined,
        featured: detail.featured,
        readingTime: detail.readingTimeMinutes,
        coverImageUrl: detail.coverImageUrl ?? undefined,
        viewCount: detail.viewCount,
        content: detail.contentMd,
      }
    } catch (e) {
      if (e instanceof ApiError && e.status === 404) {
        loadError.value = '文章不存在或未发布'
      } else {
        loadError.value = (e as Error).message || '加载失败'
      }
      fullPost.value = null
    } finally {
      loading.value = false
    }
  }

  if (!preview) {
    watch(slug, (s) => {
      fullPost.value = null
      void loadDetail(s)
    }, { immediate: true })

    useSeo(() => ({
      title: post.value?.title ?? (loadError.value ? '页面不存在' : '加载中…'),
      description: post.value?.description,
    }))
  }

  return {
    post, loading, loadError,
    prev, next,
    settings,
    items, activeId, scrollTo,
    progress, totalWords, readWords,
  }
}
