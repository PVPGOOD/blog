import { computed, onMounted, ref, watch } from 'vue'
import { fetchAnalyticsOverview, fetchAnalyticsReferrers, fetchAnalyticsSources, fetchAnalyticsTimeline, fetchAnalyticsTopPosts, fetchAnalyticsBots, type AnalyticsOverview, type AnalyticsTimelinePoint, type AnalyticsTopPost, type AnalyticsSource, type AnalyticsReferrer, type AnalyticsBot } from '@/api/analytics'

/**
 * 流量分析（不含 SEO 诊断；后者已经独立到 AdminSeoView）。
 */
export function useAdminAnalytics() {
  const days = ref(30)
  const overview = ref<AnalyticsOverview | null>(null)
  const timeline = ref<AnalyticsTimelinePoint[]>([])
  const topPosts = ref<AnalyticsTopPost[]>([])
  const sources = ref<AnalyticsSource[]>([])
  const referrers = ref<AnalyticsReferrer[]>([])
  const bots = ref<AnalyticsBot[]>([])
  const loading = ref(true)
  const error = ref('')

  async function loadAll() {
    loading.value = true
    error.value = ''
    try {
      const [o, tl, tp, src, ref_, bs] = await Promise.all([
        fetchAnalyticsOverview(days.value),
        fetchAnalyticsTimeline(days.value),
        fetchAnalyticsTopPosts(days.value, 10),
        fetchAnalyticsSources(days.value, 20),
        fetchAnalyticsReferrers(days.value, 15),
        fetchAnalyticsBots(days.value, 10),
      ])
      overview.value = o
      timeline.value = tl
      topPosts.value = tp
      sources.value = src
      referrers.value = ref_
      bots.value = bs
    } catch (e) {
      error.value = (e as Error).message
    } finally {
      loading.value = false
    }
  }

  onMounted(loadAll)
  watch(days, loadAll)

  /* ===== 趋势图渲染（纯 CSS，不引入 chart 库） ===== */
  const maxViews = computed(() => Math.max(1, ...timeline.value.map((p) => p.views)))
  const maxVisitors = computed(() => Math.max(1, ...timeline.value.map((p) => p.visitors)))

  const SOURCE_LABELS: Record<string, string> = {
    direct: '直接访问',
    search: '搜索引擎',
    social: '社交平台',
    link: '外部链接',
    internal: '站内跳转',
    email: '邮件',
  }

  /** 来源类型 → 配色（CSS var 优先，不在主题里的就用中性灰）。 */
  const SOURCE_COLORS: Record<string, string> = {
    direct: 'var(--text-soft)',
    search: 'var(--accent)',
    social: 'var(--info)',
    link: 'var(--warn)',
    internal: 'var(--text-muted)',
    email: 'var(--accent-hover)',
  }

  const DEVICE_LABELS: Record<string, string> = {
    desktop: '桌面',
    mobile: '手机',
    tablet: '平板',
    bot: '爬虫',
    other: '其它',
  }

  function srcLabel(t: string): string { return SOURCE_LABELS[t] ?? t }
  function srcColor(t: string): string { return SOURCE_COLORS[t] ?? 'var(--text-soft)' }
  function deviceLabel(d: string): string { return DEVICE_LABELS[d] ?? d }

  return {
    days,
    overview, timeline, topPosts, sources, referrers, bots,
    loading, error,
    maxViews, maxVisitors,
    srcLabel, srcColor, deviceLabel,
  }
}
