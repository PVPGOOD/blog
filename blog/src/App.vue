<script setup lang="ts">
import { computed } from 'vue'
import { RouterView, useRoute } from 'vue-router'
import AppHeader from '@/components/layout/AppHeader.vue'
import AppFooter from '@/components/layout/AppFooter.vue'
import RightSidebar from '@/components/layout/RightSidebar.vue'
import Lightbox from '@/components/common/Lightbox.vue'
import MaintenanceView from '@/views/MaintenanceView.vue'
import NotInitializedView from '@/views/NotInitializedView.vue'
import { useBackendHealth } from '@/composables/useBackendHealth'

const route = useRoute()
const { status: backendStatus, lastOnlineAt, pendingChecks } = useBackendHealth()
const isPreview = computed(() => route.name === 'post-preview')

/**
 * 两套布局：
 *  - 'plain'  → 仅 Header + 内容（登录页等不需要侧栏）
 *  - 默认       双列：Header + 内容 + 右侧栏 + Footer；文章详情走 wide
 */
const layout = computed<'plain' | 'default'>(() => {
  const m = route.meta?.layout as string | undefined
  if (m === 'plain') return m
  return 'default'
})
const layoutWide = computed(() =>
  route.path === '/' ||
  route.name === 'posts' ||
  isPreview.value ||
  route.path.startsWith('/post/') ||
  route.path.startsWith('/categories') ||
  route.path.startsWith('/tags') ||
  route.path.startsWith('/archives') ||
  route.path.startsWith('/guestbook') ||
  route.path.startsWith('/about') ||
  route.path.startsWith('/links')
)
</script>

<template>
  <main v-if="!isPreview && backendStatus === 'checking'" class="boot" aria-live="polite">
    <div class="boot-progress" role="progressbar" aria-label="正在加载页面" aria-valuemin="0" aria-valuemax="100">
      <span />
    </div>
  </main>

  <MaintenanceView
    v-else-if="!isPreview && backendStatus === 'offline'"
    :last-online-at="lastOnlineAt"
  />

  <NotInitializedView
    v-else-if="!isPreview && backendStatus === 'uninitialized'"
    :checks="pendingChecks"
  />

  <template v-else>
  <!-- Plain：Header + 居中容器，无右侧栏、无 Footer -->
  <template v-if="layout === 'plain'">
    <div class="app-bg" aria-hidden="true" />
    <AppHeader />
    <main class="main plain container">
      <RouterView />
    </main>
    <Lightbox />
  </template>

  <!-- Default：原前台双列布局 -->
  <div v-else class="site-layout">
    <div class="app-bg" aria-hidden="true" />
    <AppHeader />
    <main class="main container" :class="{ wide: layoutWide }">
      <RouterView />
      <aside v-if="!layoutWide" class="sidebar-col">
        <RightSidebar />
      </aside>
    </main>
    <AppFooter />
    <Lightbox />
  </div>
  </template>
</template>

<style scoped>
.boot {
  min-height: 100vh;
  display: grid;
  place-items: center;
  background: var(--bg);
}

.boot-progress {
  width: min(180px, 42vw);
  height: 2px;
  overflow: hidden;
  background: var(--border-strong);
}

.boot-progress span {
  display: block;
  width: 44%;
  height: 100%;
  background: var(--accent);
  animation: boot-progress 1.1s ease-in-out infinite;
}

@keyframes boot-progress {
  from { transform: translateX(-120%); }
  to { transform: translateX(330%); }
}

.site-layout {
  min-height: 100vh;
  min-height: 100dvh;
  display: flex;
  flex-direction: column;
}

.site-layout > .main {
  flex: 1;
}

.main {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 320px;
  gap: 2.5rem;
  padding: 1.25rem 1.5rem 2.5rem;
  align-items: start;
}
.main.wide {
  grid-template-columns: minmax(0, 1fr);
  justify-content: stretch;
  max-width: 1600px;
}
.main.plain {
  grid-template-columns: minmax(0, 1fr);
  max-width: 720px;
  margin: 0 auto;
}

.sidebar-col {
  position: sticky;
  top: 88px;
}

@media (max-width: 980px) {
  .main { grid-template-columns: 1fr; }
  .main.wide { grid-template-columns: 1fr; }
  .sidebar-col { position: static; }
}
</style>
