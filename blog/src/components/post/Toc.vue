<script setup lang="ts">
import { computed, ref, useId, watch } from 'vue'
import { Icon } from '@blog/common/components'
import type { TocItem } from '@/composables/useToc'
import type { TocMode } from '@/composables/useReaderSettings'

const props = defineProps<{
  mode: Exclude<TocMode, 'hidden'>
  items: TocItem[]
  activeId: string
  progress: number
}>()
const emit = defineEmits<{ jump: [id: string] }>()

const panelId = useId()
const panel = ref<HTMLElement | null>(null)
const list = ref<HTMLOListElement | null>(null)
const floating = computed(() => props.mode === 'smart')

function revealActive() {
  const scroller = list.value
  const active = scroller?.querySelector<HTMLElement>('[aria-current="location"]')
  if (!scroller?.clientHeight || !active) return

  const bounds = scroller.getBoundingClientRect()
  const row = active.getBoundingClientRect()
  if (row.top < bounds.top) scroller.scrollTop += row.top - bounds.top
  else if (row.bottom > bounds.bottom) scroller.scrollTop += row.bottom - bounds.bottom
}

watch(() => props.activeId, revealActive, { flush: 'post' })

function jump(id: string) {
  if (floating.value) panel.value?.hidePopover()
  else panel.value?.closest('details')?.removeAttribute('open')
  emit('jump', id)
}
</script>

<template>
  <component
    :is="floating ? 'div' : 'details'"
    class="toc"
    :class="{ floating }"
    @toggle="revealActive"
  >
    <button v-if="floating" type="button" class="toc-trigger" :popovertarget="panelId">
      <Icon name="list" :size="15" />
      目录
    </button>
    <summary v-else class="toc-summary">本文目录</summary>

    <nav
      :id="panelId"
      ref="panel"
      :popover="floating ? 'auto' : undefined"
      class="toc-panel"
      aria-label="本文目录"
      @toggle="revealActive"
    >
      <div v-if="floating" class="toc-head">
        <span>本文目录</span>
        <span class="toc-progress">{{ Math.round(progress * 100) }}%</span>
      </div>
      <ol ref="list" class="toc-list" role="list">
        <li v-for="item in items" :key="item.id" :class="`d${item.depth}`">
          <a
            :href="`#${item.id}`"
            :aria-current="item.id === activeId ? 'location' : undefined"
            @click.prevent="jump(item.id)"
          >{{ item.text }}</a>
        </li>
      </ol>
    </nav>
  </component>
</template>

<style scoped>
.toc {
  --toc-edge: 1rem;
  --toc-trigger-top: 5rem;
  --toc-trigger-height: 2.5rem;
  --toc-panel-top: calc(var(--toc-trigger-top) + var(--toc-trigger-height) + 0.5rem);
  color: var(--text-muted);
  font-family: var(--font-display);
  font-size: 0.875rem;
}

.toc-summary {
  width: fit-content;
  padding-block: 0.5rem;
  cursor: pointer;
}

.toc-trigger {
  position: fixed;
  z-index: 20;
  inset-block-start: var(--toc-trigger-top);
  inset-inline-end: var(--toc-edge);
  min-height: var(--toc-trigger-height);
  display: inline-flex;
  align-items: center;
  gap: 0.4rem;
  padding: 0.4rem 0.7rem;
  border: 1px solid var(--border);
  border-radius: 999px;
  background: var(--bg-elev-strong);
  color: var(--text-muted);
  font: inherit;
  cursor: pointer;
}

.toc-trigger:hover,
.toc-summary:hover { color: var(--text); }

.floating .toc-panel {
  position: fixed;
  inset: var(--toc-panel-top) var(--toc-edge) auto auto;
  width: min(15.5rem, calc(100% - 2 * var(--toc-edge)));
  margin: 0;
  padding: 0.55rem;
  border: 1px solid var(--border-strong);
  border-radius: 0.65rem;
  background: var(--bg-elev-strong);
  color: var(--text-muted);
  box-shadow: 0 0.5rem 1.75rem rgb(0 0 0 / 14%);
}

.toc-head {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: 0.5rem;
  padding: 0.35rem 0.55rem 0.5rem;
  border-bottom: 1px solid var(--border);
  color: var(--text);
  font-weight: 650;
}

.toc-progress {
  color: var(--text-soft);
  font-size: 0.75rem;
  font-weight: 400;
  font-variant-numeric: tabular-nums;
}

.toc-list {
  max-height: min(48dvh, 24rem);
  margin: 0;
  padding: 0.25rem;
  overflow: auto;
  overscroll-behavior: contain;
  scrollbar-width: thin;
  list-style: none;
}

.toc-list a {
  display: block;
  padding: 0.3rem 0.45rem;
  border-radius: 0.25rem;
  overflow-wrap: anywhere;
  line-height: 1.4;
  color: var(--text-muted);
}

.toc-list .d2 a { font-weight: 650; }
.toc-list .d3 a { padding-inline-start: 1.2rem; }
.toc-list .d4 a { padding-inline-start: 1.95rem; }
.toc-list a:hover { color: var(--text); }
.toc-list a[aria-current] {
  color: var(--accent);
  background: var(--accent-soft);
}

@media (max-width: 980px), (max-height: 480px) {
  .toc { --toc-edge: max(0.75rem, env(safe-area-inset-bottom)); }
  .toc-trigger {
    inset-block: auto var(--toc-edge);
    min-height: max(44px, var(--toc-trigger-height));
  }
  .floating .toc-panel {
    inset: auto var(--toc-edge) calc(var(--toc-edge) + max(44px, var(--toc-trigger-height)) + 0.5rem) auto;
  }
}
</style>
