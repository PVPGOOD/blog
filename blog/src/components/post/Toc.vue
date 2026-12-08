<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue'
import type { TocItem } from '@/composables/useToc'
import { useReaderSettings } from '@/composables/useReaderSettings'

const props = defineProps<{
  items: TocItem[]
  activeId: string
  /** 阅读进度 0~1 */
  progress: number
  /** 保留阅读统计参数，目录只展示进度百分比 */
  totalWords: number
  readWords: number
}>()

defineEmits<{ jump: [id: string] }>()

const { settings } = useReaderSettings()
const listRef = ref<HTMLElement | null>(null)

const visible = computed(
  () => settings.tocMode !== 'hidden' && props.items.length > 0
)
const progressPct = computed(() => Math.round(props.progress * 100))

watch(
  () => props.activeId,
  async () => {
    await nextTick()
    const list = listRef.value
    const active = list?.querySelector<HTMLElement>('.toc-item.active')
    if (!list || !active) return

    const above = active.offsetTop < list.scrollTop + 24
    const below = active.offsetTop + active.offsetHeight > list.scrollTop + list.clientHeight - 24
    if (above || below) {
      const top = active.offsetTop - list.clientHeight / 2 + active.clientHeight / 2
      list.scrollTo({ top, behavior: 'smooth' })
    }
  }
)
</script>

<template>
  <section v-if="visible" class="toc" aria-label="文章目录">
    <header class="toc-head">
      <span>本文目录</span>
      <span class="toc-progress">{{ progressPct }}%</span>
    </header>

    <ol ref="listRef" class="toc-list">
      <li
        v-for="item in items"
        :key="item.id"
        :class="['toc-item', `d${item.depth}`, { active: item.id === activeId }]"
      >
        <a :href="`#${item.id}`" @click.prevent="$emit('jump', item.id)">
          {{ item.text }}
        </a>
      </li>
    </ol>
  </section>
</template>

<style scoped>
.toc {
  width: 100%;
  min-width: 0;
  color: var(--text-muted);
  font-family: var(--font-display);
}

.toc-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 1rem;
  margin: 0 0 0.8rem 1.15rem;
  padding-bottom: 0.7rem;
  border-bottom: 1px solid var(--border);
  color: var(--text);
  font-size: 0.74rem;
  font-weight: 700;
  letter-spacing: 0.14em;
}

.toc-progress {
  color: var(--text-soft);
  font-size: 0.7rem;
  font-weight: 500;
  letter-spacing: 0;
  font-variant-numeric: tabular-nums;
}

.toc-list {
  max-height: calc(100vh - 180px);
  margin: 0;
  padding: 0.05rem 0;
  overflow-x: hidden;
  overflow-y: auto;
  list-style: none;
  border-left: 1px solid var(--border);
  scrollbar-color: var(--border-strong) transparent;
  scrollbar-width: thin;
}

.toc-list::-webkit-scrollbar { width: 3px; }
.toc-list::-webkit-scrollbar-thumb {
  background: var(--border-strong);
  border-radius: 2px;
}

.toc-item a {
  display: block;
  min-width: 0;
  margin-left: -1px;
  padding: 0.42rem 0.3rem 0.42rem 1.15rem;
  overflow-wrap: anywhere;
  border-left: 2px solid transparent;
  color: var(--text-muted);
  font-size: 0.84rem;
  line-height: 1.5;
  transition: color var(--transition), border-color var(--transition);
}

.toc-item.d2:not(:first-child) { margin-top: 0.25rem; }
.toc-item.d2 a {
  color: var(--text);
  font-weight: 600;
}

.toc-item.d3 a {
  padding-left: 2rem;
  color: var(--text-muted);
  font-size: 0.78rem;
}

.toc-item.d4 a {
  padding-left: 2.85rem;
  color: var(--text-soft);
  font-size: 0.73rem;
}

.toc-item a:hover { color: var(--text); }
.toc-item.active a {
  border-left-color: var(--accent);
  color: var(--accent);
  font-weight: 600;
}
</style>
