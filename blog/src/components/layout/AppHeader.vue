<script setup lang="ts">
import { computed, ref } from 'vue'
import { RouterLink, useRoute } from 'vue-router'
import { site } from '@/site/profile'
import ThemeToggle from '@/components/common/ThemeToggle.vue'
import SiteSettings from '@/components/common/SiteSettings.vue'
import { Icon } from '@blog/common/components'

const route = useRoute()
const menuOpen = ref(false)

const nav = [
  { to: '/posts', label: '文章' },
  { to: '/categories', label: '分类' },
  { to: '/tags', label: '标签' },
  { to: '/archives', label: '归档' },
  { to: '/guestbook', label: '留言板' },
  { to: '/links', label: '友链' },
  { to: '/about', label: '关于' },
]
const visibleNav = computed(() => nav.filter((item) => item.to !== '/guestbook' || site.guestbookEnabled))

function isActive(to: string): boolean {
  if (to === '/posts') return route.path.startsWith('/posts') || route.path.startsWith('/post/')
  return route.path.startsWith(to)
}
</script>

<template>
  <header class="site-header">
    <div class="header-inner">
      <RouterLink to="/" class="brand">
        <img decoding="async" class="brand-avatar" :src="site.avatar" :alt="site.title" />
        <span class="brand-text">{{ site.title }}</span>
      </RouterLink>

      <button
        class="menu-btn btn-icon"
        :aria-expanded="menuOpen"
        aria-label="导航菜单"
        @click="menuOpen = !menuOpen"
      >
        <Icon :name="menuOpen ? 'close' : 'menu'" />
      </button>

      <nav class="nav" :class="{ open: menuOpen }" @click="menuOpen = false">
        <ul>
          <li v-for="n in visibleNav" :key="n.to">
            <RouterLink :to="n.to" :class="{ active: isActive(n.to) }">
              {{ n.label }}
            </RouterLink>
          </li>
        </ul>
        <div class="nav-tools">
          <SiteSettings />
          <ThemeToggle />
        </div>
      </nav>
    </div>
    <div class="header-line" />
  </header>
</template>

<style scoped>
.site-header {
  position: sticky;
  top: 0;
  z-index: 50;
  background: var(--bg-elev);
  backdrop-filter: saturate(180%) blur(24px);
  -webkit-backdrop-filter: saturate(180%) blur(24px);
}
.header-inner {
  display: flex;
  align-items: center;
  justify-content: space-between;
  height: 64px;
  padding-inline: 1.5rem;
}
.brand {
  display: inline-flex;
  align-items: center;
  gap: 0.55rem;
  font-family: var(--font-display);
  font-size: 1.2rem;
  font-weight: 700;
  letter-spacing: -0.01em;
  color: var(--text);
}
.brand-avatar {
  width: 32px;
  height: 32px;
  border-radius: 50%;
  object-fit: cover;
  border: 1px solid var(--border-strong);
  box-shadow: 0 2px 8px -2px rgba(0, 0, 0, 0.18);
  background: var(--bg-soft);
  transition: border-color var(--transition), transform var(--transition);
}
.brand:hover .brand-avatar {
  border-color: var(--accent);
  transform: scale(1.04);
}
.brand:hover .brand-text { color: var(--accent); }

.nav {
  display: flex;
  align-items: center;
  gap: 1.75rem;
}
.nav ul {
  display: flex;
  list-style: none;
  margin: 0;
  padding: 0;
  gap: 1.6rem;
}
.nav a {
  font-family: var(--font-display);
  font-size: 0.92rem;
  color: var(--text-muted);
  position: relative;
  padding: 0.25rem 0;
  transition: color var(--transition);
}
.nav a:hover,
.nav a.active {
  color: var(--text);
}
.nav a.active::after {
  content: '';
  position: absolute;
  left: 0;
  right: 0;
  bottom: -8px;
  height: 2px;
  background: var(--accent);
  border-radius: 2px;
}
.nav-tools {
  display: flex;
  align-items: center;
  gap: 0.35rem;
}

.menu-btn { display: none; }

.header-line {
  height: 1px;
  background-image: linear-gradient(
    to right,
    transparent,
    var(--border-strong) 12%,
    var(--border-strong) 88%,
    transparent
  );
  opacity: 0.7;
}

@media (max-width: 820px) {
  .menu-btn { display: inline-flex; }
  .nav {
    position: absolute;
    top: 64px;
    right: 0;
    left: 0;
    background: var(--bg-elev-strong);
    backdrop-filter: saturate(180%) blur(24px);
    -webkit-backdrop-filter: saturate(180%) blur(24px);
    border-bottom: 1px solid var(--border);
    flex-direction: column;
    align-items: stretch;
    padding: 1rem 1.5rem;
    gap: 1rem;
    transform: translateY(-8px);
    opacity: 0;
    pointer-events: none;
    transition: opacity var(--transition), transform var(--transition);
  }
  .nav.open {
    opacity: 1;
    transform: none;
    pointer-events: auto;
  }
  .nav ul {
    flex-direction: column;
    gap: 0.85rem;
  }
  .nav-tools {
    border-top: 1px dashed var(--border);
    padding-top: 0.85rem;
  }
}
</style>
