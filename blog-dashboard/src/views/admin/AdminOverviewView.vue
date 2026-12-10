<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { RouterLink } from 'vue-router'
import { safeUrl } from '@blog/common'
import { fetchAnalyticsOverview, fetchAnalyticsSources, fetchAnalyticsTimeline, fetchAnalyticsTopPosts, fetchCrawlerReport, trafficSourceLabel, type AnalyticsOverview, type AnalyticsSource, type AnalyticsTimelinePoint, type AnalyticsTopPost, type CrawlerCategory, type CrawlerReport } from '@/api/analytics'
import { fetchAdminStats, type ApiStats } from '@/api/overview'
import { formatApiError } from '@/api/http'
import LineChart from '@/components/charts/LineChart.vue'
import StackedBarChart from '@/components/charts/StackedBarChart.vue'
import { formatNumber } from '@/components/charts/chartScale'
import { Icon } from '@blog/common/components'
import AnalyticsVisitIps from './AnalyticsVisitIps.vue'

const RANGES = [7, 30, 90] as const
const days = ref<number>(7)
const showVisits = ref(false)
const siteUrl = (import.meta.env.VITE_SITE_URL || 'https://blog.pvpgood.com').replace(/\/$/, '')

const stats = ref<ApiStats | null>(null)
const overview = ref<AnalyticsOverview | null>(null)
const timeline = ref<AnalyticsTimelinePoint[]>([])
const topPosts = ref<AnalyticsTopPost[]>([])
const sources = ref<AnalyticsSource[]>([])
const crawlers = ref<CrawlerReport | null>(null)
const loading = ref(true)
const errors = ref<string[]>([])

watch(days, async (period, _, onCleanup) => {
  let active = true
  onCleanup(() => { active = false })
  const failures: string[] = []
  loading.value = true
  errors.value = []
  const settle = async <T,>(label: string, p: Promise<T>): Promise<T | null> => {
    try {
      return await p
    } catch (e) {
      failures.push(`${label}：${formatApiError(e)}`)
      return null
    }
  }
  // 趋势取两倍窗口：后一半是当前窗口，前一半用来算环比
  const [s, o, tl, tp, src, cr] = await Promise.all([
    settle('内容统计', fetchAdminStats()),
    settle('流量概览', fetchAnalyticsOverview(period)),
    settle('访问趋势', fetchAnalyticsTimeline(period * 2)),
    settle('热门文章', fetchAnalyticsTopPosts(period, 8)),
    settle('访问来源', fetchAnalyticsSources(period, 8)),
    settle('爬虫抓取', fetchCrawlerReport(period)),
  ])
  if (!active) return
  stats.value = s
  overview.value = o
  timeline.value = tl ?? []
  topPosts.value = tp ?? []
  sources.value = src ?? []
  crawlers.value = cr
  errors.value = failures
  loading.value = false
}, { immediate: true })

/* ---------- 流量指标 ---------- */

const current = computed(() => timeline.value.slice(-days.value))
const previous = computed(() => timeline.value.slice(0, Math.max(0, timeline.value.length - days.value)))
const sum = (points: AnalyticsTimelinePoint[], key: 'views' | 'visitors') => points.reduce((n, p) => n + p[key], 0)

function delta(now: number, before: number): { text: string; trend: 'up' | 'down' | 'flat' } | null {
  if (previous.value.length === 0) return null
  if (before === 0) return now === 0 ? { text: '持平', trend: 'flat' } : { text: '新增', trend: 'up' }
  const pct = Math.round(((now - before) / before) * 100)
  if (pct === 0) return { text: '持平', trend: 'flat' }
  return { text: `${pct > 0 ? '+' : ''}${pct}%`, trend: pct > 0 ? 'up' : 'down' }
}

const viewsNow = computed(() => sum(current.value, 'views'))
const viewsDelta = computed(() => delta(viewsNow.value, sum(previous.value, 'views')))
const today = computed(() => timeline.value[timeline.value.length - 1] ?? null)

const trendSeries = computed(() => [
  { name: '独立浏览', color: 'var(--accent)', values: current.value.map((p) => p.views) },
  { name: '估算访客', color: 'var(--text-soft)', dashed: true, values: current.value.map((p) => p.visitors) },
])

/* ---------- 爬虫 ---------- */

const CATEGORY: Record<CrawlerCategory, { name: string; color: string }> = {
  search: { name: '搜索引擎', color: 'var(--series-1)' },
  ai: { name: 'AI', color: 'var(--series-2)' },
  social: { name: '社交预览', color: 'var(--series-3)' },
  seo: { name: 'SEO 工具', color: 'var(--series-4)' },
  other: { name: '其它', color: 'var(--series-5)' },
}
const categoryOrder: CrawlerCategory[] = ['search', 'ai', 'social', 'seo', 'other']
const crawlerSegments = categoryOrder.map((key) => ({ key, ...CATEGORY[key] }))
const crawlerRows = computed(() => (crawlers.value?.timeline ?? []).map((d) => ({ ...d }) as unknown as Record<string, number>))

const searchHits = computed(() => (crawlers.value?.crawlers ?? []).filter((c) => c.category === 'search').reduce((n, c) => n + c.hits, 0))
const lastSeenBy = (name: string) => crawlers.value?.crawlers.find((c) => c.crawler === name)?.lastSeen ?? null

function relative(iso: string | null): string {
  if (!iso) return '未抓取'
  const minutes = Math.floor((Date.now() - new Date(iso).getTime()) / 60000)
  if (minutes < 1) return '刚刚'
  if (minutes < 60) return `${minutes} 分钟前`
  const hours = Math.floor(minutes / 60)
  if (hours < 24) return `${hours} 小时前`
  return `${Math.floor(hours / 24)} 天前`
}

const statusClass = (s: number) => (s >= 500 ? 'bad' : s >= 400 ? 'warn' : s >= 300 ? 'info' : 'ok')

/* ---------- 来源与文章 ---------- */

function groupSources(rows: AnalyticsSource[]) {
  const counts = new Map<string, number>()
  for (const row of rows) {
    const name = trafficSourceLabel(row.sourceType, row.sourceName)
    counts.set(name, (counts.get(name) ?? 0) + row.count)
  }
  return [...counts].map(([name, count]) => ({ name, count })).sort((a, b) => b.count - a.count)
}
const rankedSources = computed(() => groupSources(sources.value))
const sourceMax = computed(() => Math.max(1, ...rankedSources.value.map((s) => s.count)))
</script>

<template>
  <div class="overview">
  <header class="head head--section">
    <h1 class="title">概览</h1>
    <div class="range" role="group" aria-label="统计窗口">
      <button v-for="r in RANGES" :key="r" type="button" :aria-pressed="days === r" @click="days = r">{{ r }} 天</button>
    </div>
  </header>

  <p v-if="errors.length" class="err">部分数据加载失败：{{ errors.join('；') }}</p>

  <!-- ============ 关键指标 ============ -->
  <section class="kpis" aria-label="关键指标" :aria-busy="loading">
    <div class="kpi">
      <span class="lbl">估算访客 · {{ days }} 天</span>
      <span class="num">{{ loading ? '—' : formatNumber(overview?.uniqueVisitors ?? 0) }}</span>
      <span class="sub">今日 {{ today?.visitors ?? 0 }}</span>
    </div>
    <div class="kpi">
      <span class="lbl">独立浏览 · {{ days }} 天</span>
      <span class="num">{{ loading ? '—' : formatNumber(viewsNow) }}</span>
      <span class="sub">
        <span v-if="viewsDelta" class="delta" :class="viewsDelta.trend">{{ viewsDelta.text }}</span>
        <span>较前 {{ days }} 天 · 今日 {{ today?.views ?? 0 }}</span>
      </span>
    </div>
    <div class="kpi">
      <span class="lbl">爬虫抓取 · {{ days }} 天</span>
      <span class="num">{{ formatNumber(crawlers?.totalHits ?? 0) }}</span>
      <span class="sub">搜索引擎 {{ formatNumber(searchHits) }} · {{ crawlers?.crawlers.length ?? 0 }} 个爬虫</span>
    </div>
    <div class="kpi">
      <span class="lbl">文章</span>
      <span class="num">{{ stats?.publishedPosts ?? 0 }}</span>
      <span class="sub">草稿 {{ stats?.draftPosts ?? 0 }} · 定时 {{ stats?.scheduledPosts ?? 0 }} · 累计阅读 {{ formatNumber(stats?.totalViews ?? 0) }}</span>
    </div>
    <RouterLink to="/admin/comments" class="kpi link" :class="{ attention: (stats?.pendingComments ?? 0) > 0 }">
      <span class="lbl">评论</span>
      <span class="num">{{ stats?.totalComments ?? 0 }}</span>
      <span class="sub">待审 {{ stats?.pendingComments ?? 0 }}</span>
    </RouterLink>
    <RouterLink to="/admin/links" class="kpi link" :class="{ attention: (stats?.pendingLinks ?? 0) > 0 }">
      <span class="lbl">待审友链</span>
      <span class="num">{{ stats?.pendingLinks ?? 0 }}</span>
      <span class="sub">媒体 {{ stats?.totalMedia ?? 0 }} · 用户 {{ stats?.totalUsers ?? 0 }}</span>
    </RouterLink>
  </section>

  <!-- ============ 访问趋势 ============ -->
  <section class="panel">
    <div class="panel-head">
      <h2>访问趋势</h2>
      <div class="panel-actions">
        <button class="op" type="button" :aria-expanded="showVisits" aria-controls="overview-visits" @click="showVisits = !showVisits">
          {{ showVisits ? '收起明细' : '访问明细' }}
        </button>
        <RouterLink to="/admin/analytics" class="more">流量分析 <Icon name="arrow-right" :size="12" /></RouterLink>
      </div>
    </div>
    <p v-if="loading" class="empty" role="status">正在加载访问趋势…</p>
    <LineChart v-else :labels="current.map((p) => p.date)" :series="trendSeries" :height="200" />
  </section>
  <div id="overview-visits">
    <AnalyticsVisitIps v-if="showVisits" :days="7" />
  </div>

  <div class="two">
    <!-- 热门文章 -->
    <section class="panel">
      <div class="panel-head"><h2>热门文章</h2><span class="hint">独立浏览</span></div>
      <ol v-if="topPosts.length" class="rank">
        <li v-for="(p, i) in topPosts" :key="p.slug">
          <span class="rank-no">{{ i + 1 }}</span>
          <div class="rank-body">
            <a v-if="p.slug" class="rank-title" :href="safeUrl(`${siteUrl}/post/${encodeURIComponent(p.slug)}`)" :title="p.title" target="_blank" rel="noopener noreferrer">{{ p.title }} ↗</a>
            <span v-else class="rank-title">{{ p.title }}</span>
            <span class="hint">
              访客 {{ formatNumber(p.visitors) }} · 重复 {{ formatNumber(p.repeats) }}
              <template v-if="p.crawlerHits !== undefined"> · 抓取 {{ formatNumber(p.crawlerHits) }}</template>
            </span>
            <ul v-if="p.sources?.length" class="post-sources hint" aria-label="文章来源">
              <li v-for="source in groupSources(p.sources)" :key="source.name">{{ source.name }} {{ formatNumber(source.count) }}</li>
            </ul>
          </div>
          <b class="rank-num">{{ formatNumber(p.views) }}</b>
        </li>
      </ol>
      <p v-else class="empty">这段时间还没有文章被阅读</p>
    </section>

    <!-- 访问来源 -->
    <section class="panel">
      <div class="panel-head"><h2>访问来源</h2><span class="hint">浏览次数</span></div>
      <ul v-if="rankedSources.length" class="rank">
        <li v-for="s in rankedSources" :key="s.name">
          <div class="rank-body">
            <span class="rank-title">{{ s.name }}</span>
            <span class="rank-bar"><span :style="{ width: (s.count / sourceMax) * 100 + '%' }" /></span>
          </div>
          <b class="rank-num">{{ formatNumber(s.count) }}</b>
        </li>
      </ul>
      <p v-else class="empty">暂无来源数据</p>
    </section>
  </div>

  <!-- ============ 爬虫抓取 ============ -->
  <section class="panel">
    <div class="panel-head">
      <h2>爬虫抓取</h2>
      <span class="hint">服务端识别 · Google {{ relative(lastSeenBy('Googlebot')) }} · Bing {{ relative(lastSeenBy('Bingbot')) }}</span>
    </div>

    <template v-if="crawlers && crawlers.totalHits > 0">
      <StackedBarChart :labels="crawlers.timeline.map((d) => d.date)" :segments="crawlerSegments" :rows="crawlerRows" :height="190" />

      <div class="table-wrap">
        <table class="table">
          <thead>
            <tr><th>爬虫</th><th>类型</th><th class="num-col">抓取</th><th class="num-col">页面</th><th class="num-col">错误</th><th>最近</th></tr>
          </thead>
          <tbody>
            <tr v-for="c in crawlers.crawlers" :key="c.crawler">
              <td class="strong">{{ c.crawler }}</td>
              <td><span class="cat"><span class="swatch" :style="{ background: CATEGORY[c.category]?.color }" />{{ CATEGORY[c.category]?.name ?? c.category }}</span></td>
              <td class="num-col">{{ formatNumber(c.hits) }}</td>
              <td class="num-col">{{ c.paths }}</td>
              <td class="num-col" :class="{ 'warn-text': c.errors > 0 }">{{ c.errors }}</td>
              <td class="muted-cell" :title="new Date(c.lastSeen).toLocaleString('zh-CN')">{{ relative(c.lastSeen) }}</td>
            </tr>
          </tbody>
        </table>
      </div>
    </template>
    <p v-else class="empty">
      暂无爬虫抓取记录。
    </p>
  </section>

  <div v-if="crawlers && crawlers.totalHits > 0" class="two">
    <section class="panel">
      <div class="panel-head"><h2>最常被抓取的页面</h2><span class="hint">最近一次返回的状态码</span></div>
      <ul class="rows">
        <li v-for="p in crawlers.topPaths" :key="p.path">
          <code class="path" :title="p.path">{{ p.path }}</code>
          <span class="status" :class="statusClass(p.lastStatus)">{{ p.lastStatus }}</span>
          <span class="row-meta">{{ p.crawlers }} 个爬虫</span>
          <b class="rank-num">{{ formatNumber(p.hits) }}</b>
        </li>
      </ul>
    </section>

    <section class="panel">
      <div class="panel-head"><h2>最近抓取</h2><span class="hint">最新 12 条</span></div>
      <ul class="rows">
        <li v-for="(h, i) in crawlers.recent.slice(0, 12)" :key="i">
          <span class="swatch" :style="{ background: CATEGORY[h.category]?.color }" />
          <span class="strong crawler-name">{{ h.crawler }}</span>
          <code class="path" :title="h.path">{{ h.path }}</code>
          <span class="status" :class="statusClass(h.status)">{{ h.status }}</span>
          <span class="row-meta" :title="new Date(h.at).toLocaleString('zh-CN')">{{ relative(h.at) }}</span>
        </li>
      </ul>
    </section>
  </div>

  <details class="tips">
    <summary>写作流</summary>
    <p>
      文章写在内容仓库里：用 Obsidian 打开克隆下来的仓库，「Blog: 新建文章」开始写，
      取消勾选 <code>draft</code> 后用 Git 插件推送，几秒内自动上线。仓库连接、同步记录在「<RouterLink to="/admin/content">内容仓库</RouterLink>」页。
    </p>
  </details>
  </div>
</template>

<style scoped>
.overview { max-width: 76rem; margin-inline: auto; }
.head { display: flex; align-items: baseline; justify-content: space-between; gap: 0.5rem 1rem; flex-wrap: wrap; }
.err { margin: 0 0 1rem; }

.range {
  display: inline-flex;
  gap: 0.5rem;
}
.range button {
  padding: 0.3rem 0.35rem;
  border: 0;
  border-bottom: 1px solid transparent;
  background: transparent;
  color: var(--text-muted);
  font-family: var(--font-display);
  font-size: 0.8rem;
  cursor: pointer;
}
.range button:hover { color: var(--text); }
.range button[aria-pressed='true'] { border-bottom-color: var(--accent); color: var(--accent); }

.kpis {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  margin-bottom: 1.5rem;
  border-top: 1px dashed var(--border-strong);
  transition: opacity 150ms ease;
}
.kpis[aria-busy='true'] { opacity: 0.55; }
.kpi {
  display: flex;
  flex-direction: column;
  gap: 0.3rem;
  padding: 0.9rem clamp(0.55rem, 1.4vw, 1.15rem);
  border-bottom: 1px dashed var(--border-strong);
  border-inline-start: 1px dashed var(--border);
  color: inherit;
  text-decoration: none;
}
.kpi:nth-child(3n + 1) { border-inline-start-color: transparent; }
.kpi.link:hover { background: var(--bg-soft); }
.kpi.attention .sub { color: var(--warn); }
.lbl { font-size: 0.74rem; color: var(--text-soft); }
.num {
  font-family: var(--font-display);
  font-size: 1.75rem;
  font-weight: 700;
  line-height: 1.1;
  color: var(--text);
  font-variant-numeric: tabular-nums;
}
.sub { display: flex; flex-wrap: wrap; align-items: center; gap: 0.35rem; font-size: 0.74rem; color: var(--text-soft); }
.delta { padding: 0.05rem 0.4rem; border-radius: 999px; font-weight: 600; font-variant-numeric: tabular-nums; }
.delta.up { color: #188038; background: rgba(24, 128, 56, 0.12); }
.delta.down { color: var(--danger); background: var(--danger-soft); }
.delta.flat { color: var(--text-soft); background: var(--bg-soft); }
:global(:root[data-theme='dark']) .delta.up { color: #81c995; background: rgba(129, 201, 149, 0.14); }

.panel {
  min-width: 0;
  margin-bottom: 1.5rem;
  padding: 1rem 1.15rem 1.1rem;
  border: 1px dashed var(--border-strong);
  border-radius: var(--radius);
}
.panel-head { display: flex; align-items: baseline; justify-content: space-between; flex-wrap: wrap; gap: 0.3rem 1rem; margin-bottom: 0.75rem; }
.panel-head h2 { margin: 0; font-family: var(--font-display); font-size: 0.98rem; font-weight: 700; }
.panel-actions { display: flex; flex-wrap: wrap; align-items: center; gap: 0.65rem; }
.hint { font-size: 0.74rem; color: var(--text-soft); }
.more { display: inline-flex; align-items: center; gap: 0.2rem; font-size: 0.76rem; color: var(--text-soft); }
.more:hover { color: var(--accent); }
.empty { margin: 0.5rem 0; color: var(--text-soft); font-size: 0.84rem; }

.two { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); margin-bottom: 1.5rem; }
.two > .panel { margin: 0; border: 0; border-radius: 0; }
.two > .panel + .panel { border-inline-start: 1px dashed var(--border-strong); }

.rank { margin: 0; padding: 0; list-style: none; }
.rank > li { display: grid; grid-template-columns: auto minmax(0, 1fr) auto; align-items: center; gap: 0.6rem; padding-block: 0.5rem; }
.rank > li + li { border-top: 1px dashed var(--border); }
ul.rank > li { grid-template-columns: minmax(0, 1fr) auto; }
.rank-no { min-width: 1rem; color: var(--text-soft); font-family: var(--font-code); font-size: 0.74rem; }
.rank-body { display: flex; flex-direction: column; gap: 0.25rem; min-width: 0; }
.rank-title { overflow: hidden; color: var(--text); font-size: 0.84rem; white-space: nowrap; text-overflow: ellipsis; }
a.rank-title:hover { color: var(--accent); }
.post-sources { display: flex; flex-wrap: wrap; gap: 0.15rem 0.7rem; margin: 0; padding: 0; list-style: none; }
.rank-bar { height: 2px; border-radius: 2px; background: var(--border); overflow: hidden; }
.rank-bar span { display: block; height: 100%; background: var(--text-soft); }
.rank-num { color: var(--text); font-size: 0.84rem; font-variant-numeric: tabular-nums; }

.table-wrap { margin-top: 0.9rem; overflow-x: auto; }
.table { width: 100%; border-collapse: collapse; font-size: 0.82rem; }
.table th {
  padding: 0.45rem 0.6rem;
  border-bottom: 1px dashed var(--border);
  color: var(--text-soft);
  font-weight: 500;
  font-size: 0.74rem;
  text-align: left;
  white-space: nowrap;
}
.table td { padding: 0.5rem 0.6rem; border-bottom: 1px dashed var(--border); color: var(--text-muted); white-space: nowrap; }
.table tr:last-child td { border-bottom: 0; }
.num-col { text-align: right !important; font-variant-numeric: tabular-nums; }
.strong { color: var(--text); font-weight: 600; }
.muted-cell { color: var(--text-soft); }
.warn-text { color: var(--warn); font-weight: 600; }
.cat { display: inline-flex; align-items: center; gap: 0.35rem; }
.swatch { flex: none; width: 9px; height: 9px; border-radius: 2px; display: inline-block; }

.rows { margin: 0; padding: 0; list-style: none; }
.rows li {
  display: flex;
  align-items: center;
  gap: 0.55rem;
  padding: 0.42rem 0;
  border-bottom: 1px dashed var(--border);
  font-size: 0.8rem;
}
.rows li:last-child { border-bottom: 0; }
.path {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  color: var(--text-muted);
  font-family: var(--font-code);
  font-size: 0.76rem;
  white-space: nowrap;
  text-overflow: ellipsis;
}
.crawler-name { width: min(7.5rem, 25%); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.row-meta { flex: none; color: var(--text-soft); font-size: 0.72rem; }
.status {
  flex: none;
  padding: 0.02rem 0.4rem;
  border-radius: 4px;
  font-family: var(--font-code);
  font-size: 0.7rem;
  font-weight: 600;
}
.status.ok { color: #188038; background: rgba(24, 128, 56, 0.1); }
.status.info { color: var(--info); background: var(--info-soft); }
.status.warn { color: var(--warn); background: var(--warn-soft); }
.status.bad { color: var(--danger); background: var(--danger-soft); }
:global(:root[data-theme='dark']) .status.ok { color: #81c995; background: rgba(129, 201, 149, 0.12); }

.tips {
  margin-top: 0.5rem;
  padding: 0.7rem 1rem;
  border: 1px dashed var(--border-strong);
  border-radius: var(--radius);
  color: var(--text-muted);
  font-size: 0.82rem;
}
.tips summary { cursor: pointer; color: var(--text-soft); font-weight: 600; }
.tips p { margin: 0.6rem 0 0; line-height: 1.7; }
.tips code {
  font-family: var(--font-code);
  font-size: 0.76rem;
  background: var(--code-bg);
  border: 1px solid var(--border);
  padding: 0.05em 0.35em;
  border-radius: 3px;
}

@media (min-width: 80rem) {
  .kpis { grid-template-columns: repeat(6, minmax(0, 1fr)); }
  .kpi:nth-child(4) { border-inline-start-color: var(--border); }
}
@media (max-width: 900px) {
  .two { grid-template-columns: minmax(0, 1fr); }
  .two > .panel + .panel { border-inline-start: 0; border-top: 1px dashed var(--border-strong); }
}
@media (max-width: 540px) {
  .kpis { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .kpi:nth-child(n) { border-inline-start-color: var(--border); }
  .kpi:nth-child(odd) { border-inline-start-color: transparent; }
}
</style>
