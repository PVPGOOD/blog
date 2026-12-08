import { computed, ref, toValue, watch, type MaybeRefOrGetter } from 'vue'
import { useHead } from '@unhead/vue'
import { useRoute, useRouter } from 'vue-router'
import { resolveSeo, type SeoDocument } from '@/api/client'
import { site } from '@/site/profile'

/**
 * 页面 head 由服务端 SEO 引擎统一生成（Blog.Modules.Site / IndexPolicy），前端只负责渲染：
 *   1. 首屏：边缘函数已把 head 写进 HTML，并注入 <script id="seo-data">，这里直接复用
 *   2. 站内路由切换：请求 /api/seo/resolve
 *   3. 接口不可用：退回页面传入的兜底信息（只保证标题可读，一律 noindex）
 *
 * 收录规则、canonical、OG、JSON-LD 都不要再在页面里拼装。
 */

export interface SeoFallback {
  title?: string
  description?: string
}

const cache = new Map<string, Promise<SeoDocument | null>>()

function readInjected(path: string): SeoDocument | null {
  if (typeof document === 'undefined') return null
  const el = document.getElementById('seo-data')
  if (!el?.textContent) return null
  try {
    const doc = JSON.parse(el.textContent) as SeoDocument
    return doc.path === path ? doc : null
  } catch {
    return null
  }
}

function load(path: string, q?: string): Promise<SeoDocument | null> {
  const key = q ? `${path}?q` : path
  let pending = cache.get(key)
  if (!pending) {
    const injected = q ? null : readInjected(path)
    pending = injected ? Promise.resolve(injected) : resolveSeo(path, q).catch(() => null)
    cache.set(key, pending)
    if (cache.size > 100) cache.delete(cache.keys().next().value!)
  }
  return pending
}

const isPreviewHost = () => typeof window !== 'undefined' && window.location.hostname.endsWith('.pages.dev')

export function useSeo(fallback?: MaybeRefOrGetter<SeoFallback | null | undefined>) {
  const route = useRoute()
  const router = useRouter()
  const doc = ref<SeoDocument | null>(null)

  watch(
    () => [route.path, route.query.q] as const,
    async ([path, q]) => {
      const resolved = await load(path, typeof q === 'string' && q ? q : undefined)
      if (route.path !== path) return
      if (resolved?.kind === 'redirect' && resolved.location) {
        await router.replace(resolved.location)
        return
      }
      doc.value = resolved
    },
    { immediate: true },
  )

  const head = computed(() => {
    const d = doc.value
    if (!d) {
      const f = toValue(fallback) ?? {}
      return {
        title: f.title ? `${f.title} · ${site.title}` : site.title,
        meta: [
          { name: 'description', content: f.description || site.description },
          { name: 'robots', content: 'noindex, follow' },
        ],
        link: [],
        script: [],
      }
    }

    const robots = isPreviewHost() ? 'noindex, nofollow' : d.robots
    return {
      title: d.title,
      meta: [
        ...d.meta
          .filter((m) => m.name !== 'robots')
          .map((m) => (m.property ? { property: m.property, content: m.content } : { name: m.name!, content: m.content })),
        { name: 'robots', content: robots },
      ],
      link: d.links.map((l) => ({ rel: l.rel, href: l.href, ...(l.type ? { type: l.type } : {}), ...(l.title ? { title: l.title } : {}) })),
      script: d.jsonLd.map((obj) => ({ type: 'application/ld+json', innerHTML: JSON.stringify(obj) })),
    }
  })

  useHead(() => head.value as never)

  return { document: doc }
}
