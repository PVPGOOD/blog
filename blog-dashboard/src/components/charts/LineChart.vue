<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { formatNumber, niceTicks, shortDay } from './chartScale'

export interface LineSeries {
  name: string
  color: string
  values: number[]
  dashed?: boolean
}

const props = withDefaults(defineProps<{
  labels: string[]
  series: LineSeries[]
  height?: number
}>(), { height: 220 })

const root = ref<HTMLElement | null>(null)
const width = ref(640)
let observer: ResizeObserver | null = null
onMounted(() => {
  observer = new ResizeObserver(([entry]) => {
    if (entry && entry.contentRect.width > 0) width.value = Math.floor(entry.contentRect.width)
  })
  if (root.value) observer.observe(root.value)
})
onBeforeUnmount(() => observer?.disconnect())

const pad = { top: 12, right: 22, bottom: 26, left: 40 }
const plotW = computed(() => Math.max(1, width.value - pad.left - pad.right))
const plotH = computed(() => props.height - pad.top - pad.bottom)

const maxValue = computed(() => Math.max(0, ...props.series.flatMap((s) => s.values)))
const ticks = computed(() => niceTicks(maxValue.value))
const yMax = computed(() => ticks.value[ticks.value.length - 1] || 1)

const x = (i: number) => pad.left + (props.labels.length <= 1 ? plotW.value / 2 : (i / (props.labels.length - 1)) * plotW.value)
const y = (v: number) => pad.top + plotH.value - (v / yMax.value) * plotH.value

const paths = computed(() => props.series.map((s) => ({
  ...s,
  d: s.values.map((value, index) => {
    const endX = x(index).toFixed(1)
    const endY = y(value).toFixed(1)
    if (!index) return `M${endX},${endY}`
    const middle = ((x(index - 1) + x(index)) / 2).toFixed(1)
    const startY = y(s.values[index - 1]!).toFixed(1)
    return `C${middle},${startY} ${middle},${endY} ${endX},${endY}`
  }).join(' '),
})))

const xLabels = computed(() => {
  const count = Math.min(props.labels.length, 7, Math.max(2, Math.floor(plotW.value / 58) + 1))
  return Array.from({ length: count }, (_, index) => {
    const i = Math.round(index * (props.labels.length - 1) / Math.max(1, count - 1))
    return { i, text: shortDay(props.labels[i]!) }
  })
})

const hover = ref<number | null>(null)
watch(() => props.labels, () => { hover.value = null })
function onMove(e: PointerEvent) {
  const rect = (e.currentTarget as SVGRectElement).getBoundingClientRect()
  const rel = (e.clientX - rect.left) / rect.width
  const n = props.labels.length
  hover.value = n <= 1 ? 0 : Math.min(n - 1, Math.max(0, Math.round(rel * (n - 1))))
}

const tooltipStyle = computed(() => {
  if (hover.value === null) return {}
  const left = x(hover.value)
  const flip = left > width.value * 0.6
  return { left: `${left}px`, top: `${pad.top}px`, transform: flip ? 'translateX(calc(-100% - 12px))' : 'translateX(12px)' }
})
</script>

<template>
  <div ref="root" class="line-chart">
    <ul v-if="labels.length && series.length > 1" class="legend" aria-hidden="true">
      <li v-for="s in series" :key="s.name">
        <span class="legend-line" :class="{ dashed: s.dashed }" :style="{ color: s.color }" />{{ s.name }}
      </li>
    </ul>

    <p v-if="!labels.length" class="empty">暂无访问数据</p>
    <div v-else class="plot">
      <svg :width="width" :height="height" role="img" :aria-label="series.map((s) => s.name).join('、') + ' 趋势图'">
        <g class="grid">
          <g v-for="t in ticks" :key="t">
            <line :x1="pad.left" :x2="width - pad.right" :y1="y(t)" :y2="y(t)" />
            <text :x="pad.left - 8" :y="y(t)" text-anchor="end" dominant-baseline="middle">{{ formatNumber(t) }}</text>
          </g>
          <text v-for="l in xLabels" :key="l.i" :x="x(l.i)" :y="height - 6" text-anchor="middle">{{ l.text }}</text>
        </g>

        <template v-for="p in paths" :key="p.name">
          <circle v-if="p.values.length === 1" :cx="x(0)" :cy="y(p.values[0]!)" r="3" :fill="p.color" />
          <path v-else :d="p.d" class="line" :stroke="p.color" :stroke-dasharray="p.dashed ? '4 4' : undefined" />
        </template>

        <g v-if="hover !== null">
          <line class="crosshair" :x1="x(hover)" :x2="x(hover)" :y1="pad.top" :y2="pad.top + plotH" />
          <circle v-for="s in series" :key="s.name" :cx="x(hover)" :cy="y(s.values[hover] ?? 0)" r="4.5" class="dot" :fill="s.color" />
        </g>

        <rect :x="pad.left" :y="pad.top" :width="plotW" :height="plotH" fill="transparent"
          @pointerdown="onMove" @pointermove="onMove" @pointerleave="hover = null" @pointercancel="hover = null" />
      </svg>

      <div v-if="hover !== null" class="tooltip" :style="tooltipStyle" role="status">
        <p class="tt-title">{{ labels[hover] }}</p>
        <p v-for="s in series" :key="s.name" class="tt-row">
          <span class="swatch" :style="{ background: s.color }" />
          <span class="tt-name">{{ s.name }}</span>
          <b>{{ formatNumber(s.values[hover] ?? 0) }}</b>
        </p>
      </div>
    </div>
  </div>
</template>

<style scoped>
.line-chart { width: 100%; min-width: 0; }
.plot { position: relative; }
svg { display: block; max-width: 100%; overflow: visible; }
.empty { margin: 0; color: var(--text-soft); font-size: 0.84rem; }

.legend {
  display: flex;
  gap: 1rem;
  margin: 0 0 0.5rem;
  padding: 0;
  list-style: none;
  font-size: 0.76rem;
  color: var(--text-muted);
}
.legend li { display: inline-flex; align-items: center; gap: 0.35rem; }
.legend-line { width: 12px; border-top: 2px solid currentColor; }
.legend-line.dashed { border-top-style: dashed; }
.swatch { width: 10px; height: 3px; border-radius: 2px; display: inline-block; }

.grid line { stroke: var(--border-strong); stroke-width: 1; stroke-dasharray: 2 4; }
.grid text { fill: var(--text-soft); font-size: 10.5px; font-family: var(--font-code); }

.line { fill: none; stroke-width: 1.65; stroke-linejoin: round; stroke-linecap: round; }
.crosshair { stroke: var(--border-strong); stroke-width: 1; stroke-dasharray: 3 3; }
.dot { stroke: var(--bg-elev-strong); stroke-width: 2; }

.tooltip {
  position: absolute;
  z-index: 2;
  min-width: 132px;
  padding: 0.5rem 0.65rem;
  pointer-events: none;
  background: var(--bg-elev-strong);
  border: 1px dashed var(--border-strong);
  border-radius: var(--radius);
  font-size: 0.76rem;
}
.tt-title { margin: 0 0 0.3rem; color: var(--text-soft); font-family: var(--font-code); white-space: nowrap; }
.tt-row { display: flex; align-items: center; gap: 0.4rem; margin: 0.15rem 0; color: var(--text-muted); }
.tt-row b { margin-left: auto; color: var(--text); font-variant-numeric: tabular-nums; }
</style>
