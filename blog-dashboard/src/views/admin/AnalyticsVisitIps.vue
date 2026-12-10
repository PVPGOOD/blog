<script setup lang="ts">
import { ref, watch } from 'vue'
import { fetchAnalyticsVisitIps, trafficSourceLabel } from '@/api/analytics'
import { formatApiError } from '@/api/http'
import { formatNumber } from '@/components/charts/chartScale'

const props = defineProps<{ days: number; compact?: boolean; uniqueIps?: number }>()
const page = ref(1)
const report = ref<Awaited<ReturnType<typeof fetchAnalyticsVisitIps>>>()
const error = ref('')
const dateTime = new Intl.DateTimeFormat('zh-CN', { dateStyle: 'short', timeStyle: 'short' })

function browserLabel(ua: string | null | undefined) {
  if (!ua) return ''
  if (/\bEdg(?:A|iOS)?\//i.test(ua)) return 'Edge'
  if (/\bOP[Ri](?:OS)?\//i.test(ua)) return 'Opera'
  if (/\bSamsungBrowser\//i.test(ua)) return '三星浏览器'
  if (/\bwv\b/i.test(ua)) return '内置浏览器'
  if (/\b(?:Chrome|CriOS)\//i.test(ua)) return 'Chrome'
  if (/\b(?:Firefox|FxiOS)\//i.test(ua)) return 'Firefox'
  if (/\bSafari\//i.test(ua)) return 'Safari'
  return '其他'
}

watch(page, async (current, _, onCleanup) => {
  let active = true
  onCleanup(() => { active = false })
  report.value = undefined
  error.value = ''
  try {
    const response = await fetchAnalyticsVisitIps(props.days, current)
    if (active) report.value = response
  } catch (reason) {
    if (active) error.value = formatApiError(reason, '无法加载访问明细')
  }
}, { immediate: true })
</script>

<template>
  <section :class="compact ? 'compact' : 'card-block'">
    <div v-if="compact" class="compact-head">
      <h3>最近访问 <span v-if="uniqueIps !== undefined">· {{ formatNumber(uniqueIps) }} 个 IP</span></h3>
      <span v-if="!report && !error" role="status">加载中…</span>
      <span v-else-if="report && !report.entries.length">暂无明细</span>
    </div>
    <h2 v-else>访问明细 · 按 IP</h2>
    <p v-if="!compact" class="muted">最近 7 天 · 已同意统计</p>
    <p v-if="error" class="err">{{ error }}</p>
    <p v-else-if="!compact && !report" class="muted">正在加载访问明细…</p>
    <p v-else-if="!compact && !report?.entries.length" class="muted">暂无 IP 明细。</p>
    <details v-for="entry in (compact ? report?.entries.slice(0, 5) : report?.entries)" :key="entry.ip" class="ip">
      <summary>
        <code>IP：{{ entry.ip }}</code>
        <template v-if="compact">
          <span>{{ dateTime.format(new Date(entry.lastSeen)) }}</span>
          <span v-if="entry.latestUserAgent || entry.userAgents.length === 1">UA：{{ browserLabel(entry.latestUserAgent ?? entry.userAgents[0]) }}</span>
          <span v-if="entry.latestSourceType">{{ trafficSourceLabel(entry.latestSourceType, entry.latestSourceName) }}</span>
        </template>
        <template v-else>
          <span>独立 {{ formatNumber(entry.uniqueViews) }}</span>
          <span>重复 {{ formatNumber(entry.repeats) }}</span>
        </template>
      </summary>
      <p v-if="!compact" class="muted">
        {{ dateTime.format(new Date(entry.lastSeen)) }}
        <template v-if="entry.latestPath"> · <code>{{ entry.latestPath }}</code></template>
        <template v-if="entry.latestSourceType"> · {{ trafficSourceLabel(entry.latestSourceType, entry.latestSourceName) }}</template>
        <template v-if="entry.latestUserAgent"> · UA：{{ browserLabel(entry.latestUserAgent) }}</template>
      </p>
      <p v-else-if="entry.latestPath" class="muted"><code>{{ entry.latestPath }}</code></p>
      <ul><li v-for="ua in entry.userAgents" :key="ua"><code>{{ ua }}</code></li></ul>
    </details>
    <nav v-if="!compact && (page > 1 || report?.hasMore)" class="pagination" aria-label="IP 明细分页">
      <button class="btn-ghost sm" type="button" :disabled="page === 1 || !report" @click="page--">上一页</button>
      <span>第 {{ page }} 页</span>
      <button class="btn-ghost sm" type="button" :disabled="!report?.hasMore" @click="page++">下一页</button>
    </nav>
  </section>
</template>

<style scoped>
h2 { font-size: 1rem; margin-top: 0; }
.compact { margin-top: 0.65rem; padding-top: 0.65rem; border-top: 1px dashed var(--border); }
.compact-head { display: flex; justify-content: space-between; align-items: baseline; gap: 0.5rem; }
.compact-head h3 { font-size: 0.85rem; margin: 0; }
.compact-head span { font-size: 0.75rem; color: var(--text-soft); }
.compact-head + .ip { margin-top: 0.45rem; }
.compact .ip { font-size: 0.78rem; }
.compact .ip summary > span { color: var(--text-muted); }
.ip { border-top: 1px dashed var(--border); padding-block: 0.5rem; }
.ip summary { cursor: pointer; }
.ip summary > span { display: inline-block; margin-inline-start: 0.6rem; }
.ip code { overflow-wrap: anywhere; }
.ip ul { padding-inline-start: 1.25rem; }
.pagination { display: flex; align-items: center; gap: 0.6rem; }
</style>
