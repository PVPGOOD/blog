<script setup lang="ts">
import { computed, onMounted, onUnmounted, watch } from 'vue'
import { useLightbox } from '@/composables/useLightbox'
import { Icon } from '@blog/common/components'

const { state, close, next, prev } = useLightbox()

const current = computed(() => state.items[state.index])

function onKeydown(e: KeyboardEvent) {
  if (!state.open) return
  if (e.key === 'Escape') close()
  else if (e.key === 'ArrowRight') next()
  else if (e.key === 'ArrowLeft') prev()
}

onMounted(() => window.addEventListener('keydown', onKeydown))
onUnmounted(() => window.removeEventListener('keydown', onKeydown))

watch(
  () => state.open,
  (open) => {
    document.body.style.overflow = open ? 'hidden' : ''
  }
)
</script>

<template>
  <Teleport to="body">
    <Transition name="lb">
      <div
        v-if="state.open"
        class="lb-overlay"
        role="dialog"
        aria-modal="true"
        @click.self="close"
      >
        <button class="lb-btn lb-close" aria-label="关闭" @click="close">
          <Icon name="close" :size="22" />
        </button>

        <button
          v-if="state.items.length > 1"
          class="lb-btn lb-prev"
          aria-label="上一张"
          @click.stop="prev"
        >
          <Icon name="arrow-left" :size="22" />
        </button>

        <button
          v-if="state.items.length > 1"
          class="lb-btn lb-next"
          aria-label="下一张"
          @click.stop="next"
        >
          <Icon name="arrow-right" :size="22" />
        </button>

        <figure class="lb-figure" @click.self="close">
          <img decoding="async"
            v-if="current"
            :src="current.src"
            :alt="current.alt || ''"
            class="lb-img"
            fetchpriority="high"
          />
          <figcaption v-if="current?.alt" class="lb-cap">
            {{ current.alt }}
          </figcaption>
          <span v-if="state.items.length > 1" class="lb-count">
            {{ state.index + 1 }} / {{ state.items.length }}
          </span>
        </figure>
      </div>
    </Transition>
  </Teleport>
</template>

<style scoped>
.lb-overlay {
  position: fixed;
  inset: 0;
  z-index: 100;
  background: rgba(0, 0, 0, 0.78);
  backdrop-filter: blur(12px);
  -webkit-backdrop-filter: blur(12px);
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 3rem 4rem;
}

.lb-figure {
  max-width: 100%;
  max-height: 100%;
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 0.85rem;
  margin: 0;
}

.lb-img {
  max-width: 100%;
  max-height: 80vh;
  object-fit: contain;
  border-radius: var(--radius);
  box-shadow: var(--shadow-lg);
  background: var(--bg-elev-strong);
}

.lb-cap {
  font-family: var(--font-display);
  font-size: 0.88rem;
  color: rgba(255, 255, 255, 0.78);
  text-align: center;
  max-width: 60ch;
}

.lb-count {
  font-family: var(--font-display);
  font-size: 0.78rem;
  color: rgba(255, 255, 255, 0.6);
  letter-spacing: 0.05em;
}

.lb-btn {
  position: absolute;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 44px;
  height: 44px;
  border-radius: 50%;
  background: rgba(255, 255, 255, 0.1);
  border: 1px solid rgba(255, 255, 255, 0.15);
  color: #fff;
  backdrop-filter: blur(10px);
  -webkit-backdrop-filter: blur(10px);
  transition: all var(--transition);
}
.lb-btn:hover {
  background: rgba(255, 255, 255, 0.2);
  transform: scale(1.05);
}

.lb-close { top: 1.2rem; right: 1.2rem; }
.lb-prev  { left: 1rem; top: 50%; transform: translateY(-50%); }
.lb-next  { right: 1rem; top: 50%; transform: translateY(-50%); }
.lb-prev:hover { transform: translateY(-50%) scale(1.05); }
.lb-next:hover { transform: translateY(-50%) scale(1.05); }

/* 过渡 */
.lb-enter-active,
.lb-leave-active { transition: opacity 200ms ease; }
.lb-enter-active .lb-img,
.lb-leave-active .lb-img { transition: transform 220ms ease; }
.lb-enter-from,
.lb-leave-to { opacity: 0; }
.lb-enter-from .lb-img { transform: scale(0.96); }

@media (max-width: 600px) {
  .lb-overlay { padding: 1rem; }
  .lb-prev { left: 0.5rem; }
  .lb-next { right: 0.5rem; }
}
</style>
