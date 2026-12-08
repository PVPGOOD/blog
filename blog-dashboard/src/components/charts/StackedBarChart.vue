<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { formatNumber, niceTicks, shortDay } from './chartScale'

/**
 * 按天堆叠柱状图（例如各类爬虫的抓取次数）。
 * 分段之间留 2px 背景色间隙，柱顶圆角；悬停显示当天各分段数值；图例常驻。
 */
export interface StackSegment {
  key: string
  name: string
  color: string
}

const props = withDefaults(defineProps<{
  labels: string[]
  segments: StackSegment[]
  rows: Array<Record<string, number>>
  height?: number
}>(), { height: 200 })

const root = ref<HTMLElement | null>(null)
const width = ref(640)
let observer: ResizeObserver | null = null
onMounted(() => {
  observer = new ResizeObserver(([entry]) => { width.value = Math.max(280, Math.floor(entry!.contentRect.width)) })
  if (root.value) observer.observe(root.value)
})
onBeforeUnmount(() => observer?.disconnect())

const pad = { top: 10, right: 8, bottom: 26, left: 40 }
const plotW = computed(() => width.value - pad.left - pad.right)
const plotH = computed(() => props.height - pad.top - pad.bottom)

const totals = computed(() => props.rows.map((r) => props.segments.reduce((sum, s) => sum + (r[s.key] ?? 0), 0)))
const ticks = computed(() => niceTicks(Math.max(0, ...totals.value)))
const yMax = computed(() => ticks.value[ticks.value.length - 1] || 1)
const y = (v: number) => pad.top + plotH.value - (v / yMax.value) * plotH.value

const slot = computed(() => plotW.value / Math.max(1, props.labels.length))
const barW = computed(() => Math.max(3, Math.min(22, slot.value * 0.62)))

const bars = computed(() => props.rows.map((row, i) => {
  const cx = pad.left + slot.value * (i + 0.5)
  let acc = 0
  const parts = props.segments
    .map((s) => ({ s, v: row[s.key] ?? 0 }))
    .filter((p) => p.v > 0)
    .map((p) => {
      const y0 = y(acc)
      acc += p.v
      const y1 = y(acc)
      return { key: p.s.key, color: p.s.color, y: y1, h: Math.max(0, y0 - y1) }
    })
  return { i, x: cx - barW.value / 2, parts, total: acc }
}))

const xLabels = computed(() => {
  const n = props.labels.length
  const every = Math.max(1, Math.ceil(n / 7))
  return props.labels.map((l, i) => ({ i, text: shortDay(l) })).filter(({ i }) => i % every === 0 || i === n - 1)
})

const hover = ref<number | null>(null)
const tooltipStyle = computed(() => {
  if (hover.value === null) return {}
  const left = pad.left + slot.value * (hover.value + 0.5)
  const flip = left > width.value * 0.6
  return { left: `${left}px`, top: `${pad.top}px`, transform: flip ? 'translateX(calc(-100% - 14px))' : 'translateX(14px)' }
})
</script>

<template>
  <div ref="root" class="stacked-chart">
    <ul class="legend">
      <li v-for="s in segments" :key="s.key"><span class="swatch" :style="{ background: s.color }" />{{ s.name }}</li>
    </ul>

    <div class="plot">
      <svg :width="width" :height="height" role="img" aria-label="按天堆叠柱状图">
        <g class="grid">
          <g v-for="t in ticks" :key="t">
            <line :x1="pad.left" :x2="width - pad.right" :y1="y(t)" :y2="y(t)" />
            <text :x="pad.left - 8" :y="y(t)" text-anchor="end" dominant-baseline="middle">{{ formatNumber(t) }}</text>
          </g>
          <text v-for="l in xLabels" :key="l.i" :x="pad.left + slot * (l.i + 0.5)" :y="height - 6" text-anchor="middle">{{ l.text }}</text>
        </g>

        <g v-for="b in bars" :key="b.i" :class="{ dim: hover !== null && hover !== b.i }">
          <rect
            v-for="(p, idx) in b.parts"
            :key="p.key"
            :x="b.x"
            :y="p.y"
            :width="barW"
            :height="p.h"
            :fill="p.color"
            :rx="idx === b.parts.length - 1 ? Math.min(4, barW / 2) : 0"
            class="seg"
          />
          <!-- 命中区域比柱子大：整列 -->
          <rect :x="pad.left + slot * b.i" :y="pad.top" :width="slot" :height="plotH" fill="transparent"
            @pointerenter="hover = b.i" @pointerleave="hover = null" />
        </g>
      </svg>

      <div v-if="hover !== null" class="tooltip" :style="tooltipStyle" role="status">
        <p class="tt-title">{{ labels[hover] }} · 共 {{ formatNumber(bars[hover]?.total ?? 0) }}</p>
        <p v-for="s in segments" :key="s.key" class="tt-row">
          <span class="swatch" :style="{ background: s.color }" />
          <span class="tt-name">{{ s.name }}</span>
          <b>{{ formatNumber(rows[hover]?.[s.key] ?? 0) }}</b>
        </p>
      </div>
    </div>
  </div>
</template>

<style scoped>
.stacked-chart { width: 100%; min-width: 0; }
.plot { position: relative; }
svg { display: block; overflow: visible; }

.legend {
  display: flex;
  flex-wrap: wrap;
  gap: 0.35rem 1rem;
  margin: 0 0 0.5rem;
  padding: 0;
  list-style: none;
  font-size: 0.76rem;
  color: var(--text-muted);
}
.legend li { display: inline-flex; align-items: center; gap: 0.35rem; }
.swatch { width: 9px; height: 9px; border-radius: 2px; display: inline-block; }

.grid line { stroke: var(--chart-grid); stroke-width: 1; }
.grid text { fill: var(--text-soft); font-size: 10.5px; font-family: var(--font-code); }

/* 分段之间 2px 卡片背景色间隙 */
.seg { stroke: var(--bg-elev-strong); stroke-width: 1; transition: opacity 120ms ease; }
.dim .seg { opacity: 0.45; }

.tooltip {
  position: absolute;
  z-index: 2;
  min-width: 140px;
  padding: 0.5rem 0.65rem;
  pointer-events: none;
  background: var(--bg-elev-strong);
  border: 1px solid var(--border);
  border-radius: 8px;
  box-shadow: 0 6px 20px rgba(0, 0, 0, 0.18);
  font-size: 0.76rem;
}
.tt-title { margin: 0 0 0.3rem; color: var(--text-soft); font-family: var(--font-code); white-space: nowrap; }
.tt-row { display: flex; align-items: center; gap: 0.4rem; margin: 0.15rem 0; color: var(--text-muted); }
.tt-row b { margin-left: auto; color: var(--text); font-variant-numeric: tabular-nums; }
</style>
