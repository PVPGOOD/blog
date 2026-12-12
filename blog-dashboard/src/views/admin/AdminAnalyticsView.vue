<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { safeUrl } from '@blog/common'
import {
  fetchAnalyticsBots, fetchAnalyticsOverview, fetchAnalyticsReferrers, fetchAnalyticsSources,
  fetchAnalyticsTimeline, fetchAnalyticsTopPosts, fetchCrawlerReport,
  type AnalyticsOverview, type AnalyticsTopPost, type CrawlerReport,
} from '@/api/analytics'
import { formatApiError } from '@/api/http'
import LineChart from '@/components/charts/LineChart.vue'
import { formatNumber } from '@/components/charts/chartScale'
import AnalyticsVisitIps from './AnalyticsVisitIps.vue'

const siteUrl = (import.meta.env.VITE_SITE_URL || 'https://blog.pvpgood.com').replace(/\/$/, '')
const days = ref(30)
const showVisitIps = ref(false)
const readers = ref<{ overview: AnalyticsOverview; posts: AnalyticsTopPost[] }>()
const crawl = ref<CrawlerReport>()
const details = ref<Awaited<ReturnType<typeof loadDetails>>>()
const readerError = ref('')
const crawlerError = ref('')
const detailError = ref('')

async function loadDetails(period: number) {
  const [timeline, sources, referrers, bots] = await Promise.all([
    fetchAnalyticsTimeline(period), fetchAnalyticsSources(period, 12),
    fetchAnalyticsReferrers(period, 10), fetchAnalyticsBots(period, 10),
  ])
  return { timeline, sources, referrers, bots }
}

watch(days, (period, _, onCleanup) => {
  let active = true
  onCleanup(() => { active = false })
  readers.value = undefined
  crawl.value = undefined
  details.value = undefined
  readerError.value = ''
  crawlerError.value = ''
  detailError.value = ''

  Promise.all([fetchAnalyticsOverview(period), fetchAnalyticsTopPosts(period)])
    .then(([overview, posts]) => { if (active) readers.value = { overview, posts } })
    .catch((error) => { if (active) readerError.value = formatApiError(error, '无法加载阅读数据') })
  fetchCrawlerReport(period)
    .then((report) => { if (active) crawl.value = report })
    .catch((error) => { if (active) crawlerError.value = formatApiError(error, '无法加载抓取数据') })
  loadDetails(period)
    .then((report) => { if (active) details.value = report })
    .catch((error) => { if (active) detailError.value = formatApiError(error, '无法加载流量明细') })
}, { immediate: true })

function postPath(slug: string) { return `/post/${encodeURIComponent(slug)}` }
const articleTitles = computed(() => new Map(readers.value?.posts.map((post) => [postPath(post.slug), post.title])))
const crawlRankings = computed(() => {
  const paths = crawl.value?.topPaths ?? []
  return [
    { title: '文章抓取排行', rows: crawl.value?.topPostPaths ?? paths.filter((row) => /^\/post\/[^/]+$/.test(row.path)), articles: true },
    { title: '全部路径抓取排行', rows: paths, articles: false },
  ]
})

const sourceLabels: Record<string, string> = {
  direct: '直接访问', search: '搜索引擎', social: '社交平台', link: '外部链接', internal: '站内跳转', email: '邮件',
}
const deviceLabels: Record<string, string> = { desktop: '桌面', mobile: '手机', tablet: '平板', other: '其他' }
const series = computed(() => {
  const timeline = details.value?.timeline ?? []
  return [
    { name: '独立浏览', color: 'var(--series-1)', values: timeline.map((row) => row.views) },
    { name: '估算访客', color: 'var(--series-2)', values: timeline.map((row) => row.visitors) },
  ]
})
</script>

<template>
  <header class="head analytics-head">
    <div>
      <h1 class="title">流量分析</h1>
      <p class="muted">查看哪些文章被阅读，以及哪些页面最常被爬虫抓取。</p>
    </div>
    <label class="field">
      <span>统计窗口</span>
      <select v-model.number="days">
        <option v-for="period in [7, 14, 30, 60, 90]" :key="period" :value="period">最近 {{ period }} 天</option>
      </select>
    </label>
  </header>

  <dl class="card-block totals">
    <div>
      <dt>独立浏览</dt>
      <dd>{{ readers ? formatNumber(readers.overview.uniqueViews) : '—' }}</dd>
      <button class="btn-ghost sm" type="button" :aria-expanded="showVisitIps" aria-controls="analytics-visit-ips" @click="showVisitIps = !showVisitIps">
        {{ showVisitIps ? '收起访问明细' : '查看访问明细' }}
      </button>
    </div>
    <div><dt>估算访客</dt><dd>{{ readers ? formatNumber(readers.overview.uniqueVisitors) : '—' }}</dd></div>
    <div><dt>爬虫抓取</dt><dd>{{ crawl ? formatNumber(crawl.totalHits) : '—' }}</dd></div>
  </dl>
  <div id="analytics-visit-ips">
    <AnalyticsVisitIps v-if="showVisitIps" :key="days" :days="days" />
  </div>

  <section class="card-block">
    <h2>文章阅读排行</h2>
    <p class="muted">同一浏览器 30 分钟内阅读同一页面，计作一次独立浏览。估算访客按统计标识计数，历史数据仍保留。</p>
    <p v-if="readerError" class="err">{{ readerError }}</p>
    <p v-else-if="!readers" class="muted">正在加载阅读数据…</p>
    <table v-else-if="readers.posts.length" aria-label="文章阅读排行">
      <thead><tr><th scope="col">文章</th><th scope="col">独立浏览</th><th scope="col">估算访客</th></tr></thead>
      <tbody>
        <tr v-for="post in readers.posts" :key="post.slug">
          <td><a :href="safeUrl(siteUrl + postPath(post.slug))" target="_blank" rel="noopener noreferrer">{{ post.title }}</a></td>
          <td>{{ formatNumber(post.views) }}</td>
          <td>{{ formatNumber(post.visitors) }}</td>
        </tr>
      </tbody>
    </table>
    <p v-else class="muted">所选时段暂无文章阅读数据。</p>
  </section>

  <div class="crawl-grid">
    <section v-for="ranking in crawlRankings" :key="ranking.title" class="card-block">
      <h2>{{ ranking.title }}</h2>
      <p v-if="crawlerError" class="err">{{ crawlerError }}</p>
      <p v-else-if="!crawl" class="muted">正在加载抓取数据…</p>
      <table v-else-if="ranking.rows.length" :aria-label="ranking.title">
        <thead><tr><th scope="col">{{ ranking.articles ? '文章路径' : '路径' }}</th><th scope="col">抓取次数</th><th scope="col">最近状态</th></tr></thead>
        <tbody>
          <tr v-for="row in ranking.rows" :key="row.path">
            <td>
              <strong v-if="ranking.articles && articleTitles.has(row.path)">{{ articleTitles.get(row.path) }}</strong>
              <code>{{ row.path }}</code>
            </td>
            <td>{{ formatNumber(row.hits) }}</td>
            <td :class="{ 'status-error': row.lastStatus >= 400 }">{{ row.lastStatus }}</td>
          </tr>
        </tbody>
      </table>
      <p v-else class="muted">所选时段暂无{{ ranking.articles ? '文章' : '路径' }}抓取记录。</p>
    </section>
  </div>
  <p class="muted crawl-note">抓取排行只统计服务端识别到的请求（含失败响应）。仅由静态入口响应的请求不在其中，抓取也不计入文章阅读量。</p>

  <details class="card-block more">
    <summary>流量明细</summary>
    <p v-if="readers" class="muted">
      已记录浏览 {{ formatNumber(readers.overview.totalViews) }}（含重复） · 脚本机器流量 {{ formatNumber(readers.overview.botViews) }}
      <template v-for="device in readers.overview.devices" :key="device.device">
        · {{ deviceLabels[device.device] ?? device.device }} {{ formatNumber(device.count) }}
      </template>
    </p>
    <p v-if="detailError" class="err">{{ detailError }}</p>
    <p v-else-if="!details" class="muted">正在加载流量明细…</p>
    <template v-else>
      <LineChart :labels="details.timeline.map((row) => row.date)" :series="series" :height="180" />
      <div class="crawl-grid">
        <section>
          <h2>访问来源</h2>
          <ul v-if="details.sources.length">
            <li v-for="(item, index) in details.sources" :key="index">
              {{ item.sourceName || sourceLabels[item.sourceType] || item.sourceType }} · {{ formatNumber(item.count) }}
            </li>
          </ul>
          <p v-else class="muted">暂无来源数据。</p>
        </section>
        <section v-if="details.referrers.length">
          <h2>外部来源</h2>
          <ul><li v-for="item in details.referrers" :key="item.referrer">{{ item.referrer }} · {{ formatNumber(item.count) }}</li></ul>
        </section>
        <section v-if="details.bots.length">
          <h2>脚本机器流量</h2>
          <ul><li v-for="item in details.bots" :key="item.ua">{{ item.ua }} · {{ formatNumber(item.count) }}</li></ul>
        </section>
      </div>
    </template>
  </details>
</template>

<style scoped>
.analytics-head { align-items: end; }
.analytics-head .field { margin: 0; }
.totals { display: grid; grid-template-columns: repeat(3, 1fr); gap: 0.5rem; }
.totals dt { color: var(--text-soft); font-size: 0.82rem; }
.totals dd { margin: 0.2rem 0 0; color: var(--accent); font-size: 1.5rem; font-weight: 700; }
h2 { margin: 0 0 0.65rem; font-size: 1rem; }
.card-block > p { font-size: 0.85rem; }
.crawl-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 0.85rem; }
.crawl-grid .card-block { margin-bottom: 0; }
.crawl-note { font-size: 0.8rem; margin-bottom: 1rem; }
table { width: 100%; border-collapse: collapse; font-size: 0.85rem; }
th, td { padding: 0.55rem 0.4rem; text-align: right; border-bottom: 1px solid var(--border); }
th:first-child, td:first-child { text-align: left; width: 100%; overflow-wrap: anywhere; }
th { white-space: nowrap; font-weight: 500; color: var(--text-soft); }
td { font-variant-numeric: tabular-nums; }
td a { color: var(--text); }
td a:hover { color: var(--accent); }
td strong { display: block; }
td code { font-size: 0.8em; }
.status-error { color: var(--danger); }
.more summary { cursor: pointer; }
.more ul { padding-inline-start: 1.25rem; overflow-wrap: anywhere; }
@media (max-width: 900px) { .crawl-grid { grid-template-columns: minmax(0, 1fr); } }
</style>
