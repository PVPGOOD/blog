<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { RouterLink } from 'vue-router'
import { fetchAnalyticsOverview, fetchAnalyticsSources, fetchAnalyticsTimeline, fetchAnalyticsTopPosts, fetchCrawlerReport, type AnalyticsOverview, type AnalyticsSource, type AnalyticsTimelinePoint, type AnalyticsTopPost, type CrawlerCategory, type CrawlerReport } from '@/api/analytics'
import { fetchAdminStats, type ApiStats } from '@/api/overview'
import LineChart from '@/components/charts/LineChart.vue'
import StackedBarChart from '@/components/charts/StackedBarChart.vue'
import { formatNumber } from '@/components/charts/chartScale'
import { Icon } from '@blog/common/components'

/**
 * 概览面板：内容、流量、爬虫三块。统计窗口统一由右上角选择，所有图表与指标跟随。
 *   流量  来自前台页面上报（已剔除爬虫与后台）
 *   爬虫  来自服务端识别（前台边缘函数转发 UA，覆盖不执行 JS 的搜索引擎爬虫）
 */
const RANGES = [7, 30, 90] as const
const days = ref<number>(30)

const stats = ref<ApiStats | null>(null)
const overview = ref<AnalyticsOverview | null>(null)
const timeline = ref<AnalyticsTimelinePoint[]>([])
const topPosts = ref<AnalyticsTopPost[]>([])
const sources = ref<AnalyticsSource[]>([])
const crawlers = ref<CrawlerReport | null>(null)
const loading = ref(true)
const errors = ref<string[]>([])

async function load() {
  loading.value = true
  errors.value = []
  const settle = async <T,>(label: string, p: Promise<T>): Promise<T | null> => {
    try {
      return await p
    } catch (e) {
      errors.value.push(`${label}：${(e as Error).message}`)
      return null
    }
  }
  // 趋势取两倍窗口：后一半是当前窗口，前一半用来算环比
  const [s, o, tl, tp, src, cr] = await Promise.all([
    settle('内容统计', fetchAdminStats()),
    settle('流量概览', fetchAnalyticsOverview(days.value)),
    settle('访问趋势', fetchAnalyticsTimeline(days.value * 2)),
    settle('热门文章', fetchAnalyticsTopPosts(days.value, 8)),
    settle('访问来源', fetchAnalyticsSources(days.value, 8)),
    settle('爬虫抓取', fetchCrawlerReport(days.value)),
  ])
  stats.value = s
  overview.value = o
  timeline.value = tl ?? []
  topPosts.value = tp ?? []
  sources.value = src ?? []
  crawlers.value = cr
  loading.value = false
}

onMounted(load)
watch(days, load)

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
  { name: '浏览量', color: 'var(--series-1)', values: current.value.map((p) => p.views) },
  { name: '访客', color: 'var(--series-2)', values: current.value.map((p) => p.visitors) },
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

const SOURCE_LABELS: Record<string, string> = {
  direct: '直接访问', search: '搜索引擎', social: '社交平台', link: '外部链接', internal: '站内跳转', email: '邮件',
}
const sourceMax = computed(() => Math.max(1, ...sources.value.map((s) => s.count)))
const topMax = computed(() => Math.max(1, ...topPosts.value.map((p) => p.views)))
</script>

<template>
  <header class="head">
    <div>
      <h1 class="title">概览</h1>
      <p class="muted">内容、访客流量与搜索引擎抓取情况。</p>
    </div>
    <div class="range" role="group" aria-label="统计窗口">
      <button v-for="r in RANGES" :key="r" type="button" :class="{ active: days === r }" @click="days = r">{{ r }} 天</button>
    </div>
  </header>

  <p v-if="errors.length" class="err">部分数据加载失败：{{ errors.join('；') }}</p>

  <!-- ============ 关键指标 ============ -->
  <section class="kpis" :class="{ loading }">
    <div class="kpi">
      <span class="lbl">浏览量 · {{ days }} 天</span>
      <span class="num">{{ formatNumber(viewsNow) }}</span>
      <span class="sub">
        <span v-if="viewsDelta" class="delta" :class="viewsDelta.trend">{{ viewsDelta.text }}</span>
        <span>较前 {{ days }} 天 · 今日 {{ today?.views ?? 0 }}</span>
      </span>
    </div>
    <div class="kpi">
      <span class="lbl">独立访客 · {{ days }} 天</span>
      <span class="num">{{ formatNumber(overview?.uniqueVisitors ?? 0) }}</span>
      <span class="sub">今日 {{ today?.visitors ?? 0 }} · 按浏览器会话估算</span>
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
      <RouterLink to="/admin/analytics" class="more">流量分析 <Icon name="arrow-right" :size="12" /></RouterLink>
    </div>
    <LineChart v-if="current.length" :labels="current.map((p) => p.date)" :series="trendSeries" :height="230" />
    <p v-else class="empty">暂无数据</p>
  </section>

  <div class="two">
    <!-- 热门文章 -->
    <section class="panel">
      <div class="panel-head"><h2>热门文章</h2><span class="hint">独立浏览</span></div>
      <ol v-if="topPosts.length" class="rank">
        <li v-for="(p, i) in topPosts" :key="p.slug">
          <span class="rank-no">{{ i + 1 }}</span>
          <div class="rank-body">
            <span class="rank-title" :title="p.title">{{ p.title }}</span>
            <span class="rank-bar"><span :style="{ width: (p.views / topMax) * 100 + '%' }" /></span>
          </div>
          <b class="rank-num">{{ formatNumber(p.views) }}</b>
        </li>
      </ol>
      <p v-else class="empty">这段时间还没有文章被阅读</p>
    </section>

    <!-- 访问来源 -->
    <section class="panel">
      <div class="panel-head"><h2>访问来源</h2><span class="hint">搜索引擎 / 社交 / 外链</span></div>
      <ul v-if="sources.length" class="rank">
        <li v-for="(s, i) in sources" :key="i">
          <div class="rank-body">
            <span class="rank-title">{{ s.sourceName ?? SOURCE_LABELS[s.sourceType] ?? s.sourceType }}
              <small v-if="s.sourceName">{{ SOURCE_LABELS[s.sourceType] ?? s.sourceType }}</small>
            </span>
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
      还没有记录到爬虫抓取。搜索引擎访问前台页面、robots.txt、sitemap 或 RSS 后会出现在这里（需要前台与后端都已更新）。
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
</template>

<style scoped>
.head { display: flex; align-items: flex-end; justify-content: space-between; gap: 1rem; flex-wrap: wrap; }
.muted { margin: 0; color: var(--text-muted); font-size: 0.86rem; }
.err { font-size: 0.82rem; margin: 0 0 1rem; }

.range {
  display: inline-flex;
  padding: 3px;
  border: 1px solid var(--border);
  border-radius: 999px;
  background: var(--bg-elev);
}
.range button {
  padding: 0.3rem 0.85rem;
  border: 0;
  border-radius: 999px;
  background: transparent;
  color: var(--text-muted);
  font-family: var(--font-display);
  font-size: 0.8rem;
  cursor: pointer;
}
.range button.active { background: var(--accent-soft); color: var(--accent); font-weight: 600; }

/* 指标卡 */
.kpis {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(150px, 1fr));
  gap: 0.75rem;
  margin-bottom: 1rem;
  transition: opacity 150ms ease;
}
.kpis.loading { opacity: 0.55; }
.kpi {
  display: flex;
  flex-direction: column;
  gap: 0.3rem;
  padding: 0.95rem 1.05rem;
  background: var(--bg-elev-strong);
  border: 1px solid var(--border);
  border-radius: var(--radius);
  color: inherit;
  text-decoration: none;
}
.kpi.link:hover { border-color: var(--border-strong); }
.kpi.attention { border-color: color-mix(in srgb, var(--warn) 55%, var(--border)); }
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
:root[data-theme='dark'] .delta.up { color: #81c995; background: rgba(129, 201, 149, 0.14); }

/* 面板 */
.panel {
  min-width: 0;
  margin-bottom: 1rem;
  padding: 1rem 1.15rem 1.1rem;
  background: var(--bg-elev-strong);
  border: 1px solid var(--border);
  border-radius: var(--radius);
}
.panel-head { display: flex; align-items: baseline; justify-content: space-between; gap: 1rem; margin-bottom: 0.75rem; }
.panel-head h2 { margin: 0; font-family: var(--font-display); font-size: 0.98rem; font-weight: 700; }
.hint { font-size: 0.74rem; color: var(--text-soft); }
.more { display: inline-flex; align-items: center; gap: 0.2rem; font-size: 0.76rem; color: var(--text-soft); }
.more:hover { color: var(--accent); }
.empty { margin: 0.5rem 0; color: var(--text-soft); font-size: 0.84rem; }

.two { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 1rem; }
.two > .panel { margin-bottom: 1rem; }

/* 排行列表（文章 / 来源） */
.rank { margin: 0; padding: 0; list-style: none; display: flex; flex-direction: column; gap: 0.55rem; }
.rank li { display: grid; grid-template-columns: auto minmax(0, 1fr) auto; align-items: center; gap: 0.6rem; }
ul.rank li { grid-template-columns: minmax(0, 1fr) auto; }
.rank-no { width: 1.3rem; color: var(--text-soft); font-family: var(--font-code); font-size: 0.74rem; text-align: right; }
.rank-body { display: flex; flex-direction: column; gap: 0.25rem; min-width: 0; }
.rank-title { overflow: hidden; color: var(--text); font-size: 0.84rem; white-space: nowrap; text-overflow: ellipsis; }
.rank-title small { margin-left: 0.35rem; color: var(--text-soft); font-size: 0.7rem; }
.rank-bar { height: 4px; border-radius: 2px; background: var(--bg-soft); overflow: hidden; }
.rank-bar span { display: block; height: 100%; border-radius: 2px; background: var(--series-1); }
.rank-num { color: var(--text); font-size: 0.84rem; font-variant-numeric: tabular-nums; }

/* 爬虫表格 */
.table-wrap { margin-top: 0.9rem; overflow-x: auto; }
.table { width: 100%; border-collapse: collapse; font-size: 0.82rem; }
.table th {
  padding: 0.45rem 0.6rem;
  border-bottom: 1px solid var(--border);
  color: var(--text-soft);
  font-weight: 500;
  font-size: 0.74rem;
  text-align: left;
  white-space: nowrap;
}
.table td { padding: 0.5rem 0.6rem; border-bottom: 1px solid var(--border); color: var(--text-muted); white-space: nowrap; }
.table tr:last-child td { border-bottom: 0; }
.num-col { text-align: right !important; font-variant-numeric: tabular-nums; }
.strong { color: var(--text); font-weight: 600; }
.muted-cell { color: var(--text-soft); }
.warn-text { color: var(--warn); font-weight: 600; }
.cat { display: inline-flex; align-items: center; gap: 0.35rem; }
.swatch { flex: none; width: 9px; height: 9px; border-radius: 2px; display: inline-block; }

/* 页面 / 最近抓取 */
.rows { margin: 0; padding: 0; list-style: none; }
.rows li {
  display: flex;
  align-items: center;
  gap: 0.55rem;
  padding: 0.42rem 0;
  border-bottom: 1px solid var(--border);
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
.crawler-name { flex: none; width: 7.5rem; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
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
:root[data-theme='dark'] .status.ok { color: #81c995; background: rgba(129, 201, 149, 0.12); }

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

@media (max-width: 900px) {
  .two { grid-template-columns: minmax(0, 1fr); }
}
</style>
