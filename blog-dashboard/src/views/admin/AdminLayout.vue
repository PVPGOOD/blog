<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, watch } from 'vue'
import { clearPending, refreshPending, usePendingCounts } from '@/composables/usePendingCounts'
import { RouterLink, RouterView, useRoute, useRouter } from 'vue-router'
import { useAuth } from '@/composables/useAuth'
import { Icon } from '@blog/common/components'
import ThemeToggle from '@/components/common/ThemeToggle.vue'
import { useBackendVersion } from '@/composables/useBackendVersion'
import { ACCEPTED_BACKEND_TEXT, FRONTEND_BUILD } from '@/api/contract'

const route = useRoute()
const router = useRouter()
const { state: auth, ensureInit, logout } = useAuth()
const siteUrl = import.meta.env.VITE_SITE_URL || '/'
const backend = useBackendVersion()

const short = (sha: string | null | undefined) => (sha ? sha.slice(0, 7) : '')
const fmtTime = (iso: string | null | undefined) => {
  if (!iso) return '-'
  const d = new Date(iso)
  return Number.isNaN(d.getTime()) ? iso : d.toLocaleString('zh-CN', { hour12: false })
}

const frontendLabel = computed(() => FRONTEND_BUILD.version ?? (short(FRONTEND_BUILD.commit) || 'dev'))
const frontendTitle = computed(() =>
  `后台 ${FRONTEND_BUILD.version ?? '未打 tag'}
commit ${FRONTEND_BUILD.commit ?? '-'}
构建 ${fmtTime(FRONTEND_BUILD.buildTime)}
接受后端 ${ACCEPTED_BACKEND_TEXT}`)

const backendLabel = computed(() => {
  if (backend.state === 'unknown') return '…'
  if (backend.state === 'unreachable') return '无法连接'
  return backend.shortCommit ? `${backend.version} · ${short(backend.shortCommit)}` : (backend.version ?? '-')
})
const backendTitle = computed(() => {
  if (backend.state === 'unknown') return '检查中'
  if (backend.state === 'unreachable') return `无法连接后端：${backend.error ?? ''}`
  const state = { ok: '在接受范围内', incompatible: '不在接受范围内', unversioned: '非 tag 构建，无法判断' }[backend.state]
  const d = backend.details
  const extra = d ? `
commit ${d.commit ?? '-'}
构建 ${fmtTime(d.buildTime)}
启动 ${fmtTime(d.startedAt)}
${d.runtime}` : ''
  return `后端 ${backend.header}（${state}，接受 ${ACCEPTED_BACKEND_TEXT}）${extra}`
})
const incompatible = computed(() => (backend.state === 'incompatible' ? backend.version : null))

const pending = usePendingCounts()
const badgeFor = (to: string) => (to === '/admin/links' ? pending.links : to === '/admin/comments' ? pending.comments : 0)

let pollTimer: ReturnType<typeof setInterval> | undefined
const onVisible = () => { if (document.visibilityState === 'visible') refreshPending() }

onMounted(async () => {
  await ensureInit()
  if (!auth.user || auth.user.permissions.length === 0) {
    router.replace({ path: '/login', query: { redirect: route.fullPath } })
    return
  }
  refreshPending()
  pollTimer = setInterval(refreshPending, 60_000)
  document.addEventListener('visibilitychange', onVisible)
})
onBeforeUnmount(() => {
  clearInterval(pollTimer)
  document.removeEventListener('visibilitychange', onVisible)
})
watch(() => route.path, () => { if (auth.user) refreshPending() })

async function onLogout() {
  await logout()
  clearPending()
  router.replace('/login')
}

const items = [
  { to: '/admin', icon: 'home', label: '概览', exact: true },
  { to: '/admin/posts', icon: 'list', label: '文章' },
  { to: '/admin/content', icon: 'git', label: '内容仓库' },
  { to: '/admin/categories', icon: 'folder', label: '分类' },
  { to: '/admin/comments', icon: 'message', label: '评论' },
  { to: '/admin/analytics', icon: 'sliders', label: '流量分析' },
  { to: '/admin/seo', icon: 'search', label: 'SEO' },
  { to: '/admin/links', icon: 'link', label: '友链' },
  { to: '/admin/profile', icon: 'user', label: '首页与资料' },
  { to: '/admin/copy', icon: 'type', label: '页面文案' },
  { to: '/admin/about', icon: 'info', label: '关于页' },
  { to: '/admin/tokens', icon: 'type', label: 'Token' },
  { to: '/admin/audit', icon: 'archive', label: '审计' },
] as const

function isActive(it: { to: string; exact?: boolean }) {
  return it.exact ? route.path === it.to : route.path.startsWith(it.to)
}
</script>

<template>
  <div class="admin-shell">
    <aside class="side">
      <div class="brand">
        <a :href="siteUrl" class="brand-link" title="返回前台">
          <Icon name="arrow-left" :size="14" />
          <span>前台</span>
        </a>
        <span class="brand-name">博客管理</span>
      </div>

      <nav class="nav" aria-label="后台导航">
        <RouterLink
          v-for="it in items"
          :key="it.to"
          :to="it.to"
          class="nav-item"
          :class="{ active: isActive(it) }"
        >
          <Icon :name="it.icon" :size="14" />
          <span>{{ it.label }}</span>
          <span v-if="badgeFor(it.to) > 0" class="nav-badge" :title="`${badgeFor(it.to)} 条待审核`">{{ badgeFor(it.to) > 99 ? '99+' : badgeFor(it.to) }}</span>
        </RouterLink>
      </nav>

      <div class="side-foot">
        <div v-if="auth.user" class="user">
          <span class="user-email">{{ auth.user.email }}</span>
          <span class="user-role">{{ auth.user.roles.join(', ') }}</span>
        </div>
        <dl class="build" aria-label="版本">
          <div :title="frontendTitle">
            <dt>后台</dt>
            <dd>{{ frontendLabel }}</dd>
          </div>
          <div :title="backendTitle" :class="backend.state">
            <dt>后端</dt>
            <dd>{{ backendLabel }}</dd>
          </div>
        </dl>
        <div class="row">
          <ThemeToggle />
          <button class="op danger" type="button" @click="onLogout" title="退出登录">
            <Icon name="reset" :size="13" />
            <span>退出</span>
          </button>
        </div>
      </div>
    </aside>

    <main class="content">
      <p v-if="incompatible" class="contract-warn" role="alert">
        后端版本 {{ incompatible }} 不在本后台接受的范围（{{ ACCEPTED_BACKEND_TEXT }}）内，部分功能可能异常。请发布与之匹配的后台，或回退后端。
      </p>
      <RouterView v-if="auth.user && auth.user.permissions.length > 0" />
      <p v-else class="checking">校验权限中…</p>
    </main>
  </div>
</template>

<style scoped>
.admin-shell {
  display: grid;
  grid-template-columns: 12.5rem minmax(0, 1fr);
  min-height: 100vh;
  background: var(--bg);
  font-family: var(--font-display);
}

.side {
  border-inline-end: 1px dashed var(--border-strong);
  padding: 1.5rem 1rem 1rem;
  display: flex;
  flex-direction: column;
  gap: 0.85rem;
  position: sticky;
  top: 0;
  height: 100dvh;
  overflow-y: auto;
}

.brand {
  display: flex;
  flex-direction: column;
  gap: 0.4rem;
  align-items: flex-start;
  padding: 0 0.55rem 0.9rem;
  border-bottom: 1px dashed var(--border);
}
.brand-link {
  display: inline-flex;
  align-items: center;
  gap: 0.35rem;
  font-size: 0.78rem;
  color: var(--text-soft);
}
.brand-link:hover { color: var(--accent); }
.brand-name {
  font-size: 1.05rem;
  font-weight: 700;
  letter-spacing: -0.02em;
  color: var(--text);
}

.nav {
  display: flex;
  flex-direction: column;
  gap: 0.15rem;
  flex: 1;
}
.nav-item {
  display: inline-flex;
  align-items: center;
  gap: 0.55rem;
  padding: 0.42rem 0.55rem;
  border-inline-start: 2px solid transparent;
  border-radius: 0 var(--radius) var(--radius) 0;
  font-size: 0.86rem;
  color: var(--text-muted);
  transition: color var(--transition), background-color var(--transition);
}
.nav-item:hover {
  background: var(--bg-soft);
  color: var(--text);
}
.nav-item.active {
  border-inline-start-color: var(--accent);
  color: var(--accent);
  font-weight: 600;
}

.nav-badge {
  margin-left: auto;
  min-width: 1.35rem;
  padding: 0 0.4rem;
  border-radius: 999px;
  background: var(--accent);
  color: var(--bg);
  font-size: 0.68rem;
  font-weight: 700;
  line-height: 1.15rem;
  text-align: center;
}

.side-foot {
  display: flex;
  flex-direction: column;
  gap: 0.6rem;
  padding: 0.8rem 0.55rem 0;
  border-top: 1px dashed var(--border);
}
.user {
  display: flex;
  flex-direction: column;
  gap: 0.15rem;
  font-size: 0.78rem;
}
.user-email {
  color: var(--text);
  font-weight: 600;
  word-break: break-all;
}
.user-role {
  font-size: 0.68rem;
  text-transform: uppercase;
  letter-spacing: 0.08em;
  color: var(--accent);
}
.row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.4rem;
}
.build {
  display: flex;
  flex-direction: column;
  gap: 0.15rem;
  margin: 0;
  font-family: var(--font-mono, ui-monospace, monospace);
  font-size: 0.68rem;
  color: var(--text-soft);
}
.build > div {
  display: flex;
  gap: 0.4rem;
  cursor: help;
}
.build dt { min-width: 2.2em; }
.build dd { margin: 0; color: var(--text-muted); word-break: break-all; }
.build .incompatible dd,
.build .unreachable dd { color: var(--danger); font-weight: 600; }
.contract-warn {
  margin: 0 0 1.2rem;
  padding: 0.7rem 0.9rem;
  border: 1px solid var(--danger);
  border-radius: 6px;
  color: var(--danger);
  font-size: 0.84rem;
}

.content {
  padding: 1.6rem 1.8rem 3rem;
  min-width: 0;
  overflow-x: auto;
}
.checking {
  font-family: var(--font-display);
  color: var(--text-soft);
  padding: 2rem 0;
}

@media (max-width: 820px) {
  .admin-shell {
    grid-template-columns: 1fr;
  }
  .side {
    position: static;
    height: auto;
    overflow: visible;
    border-inline-end: none;
    border-bottom: 1px dashed var(--border-strong);
    gap: 0.75rem;
  }
  .brand {
    flex-direction: row-reverse;
    justify-content: space-between;
    align-items: baseline;
  }
  .nav {
    flex-direction: row;
    flex-wrap: wrap;
    gap: 0.15rem 0.3rem;
  }
  .nav-item {
    border-inline-start: 0;
    border-bottom: 2px solid transparent;
    border-radius: 0;
  }
  .nav-item.active {
    border-bottom-color: var(--accent);
  }
  .side-foot {
    flex-direction: row;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
  }
  .content {
    padding-inline: 1rem;
  }
}
</style>
