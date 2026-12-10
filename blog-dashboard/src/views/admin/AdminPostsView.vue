<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue'
import { RouterLink } from 'vue-router'
import { Icon } from '@blog/common/components'
import { POST_STATUS_LABELS, useAdminPosts, type PostStatusFilter } from './AdminPostsView'
import { type AdminPostSummary } from '@/api/content'
import { openPostPreview } from './openPostPreview'

const {
  list, total, loading, error, filter, q, lockedCount, repo, repoChecked,
  editUrl,
  busy, notice, toggleLock, syncNow,
} = useAdminPosts()

const FILTERS: PostStatusFilter[] = ['active', 'published', 'draft', 'scheduled', 'removed']
const siteUrl = (import.meta.env.VITE_SITE_URL || '').replace(/\/$/, '')

const isLive = (p: AdminPostSummary) => p.status === 'published' && !p.lock
function preview(post: AdminPostSummary) {
  const error = openPostPreview(post.id, siteUrl)
  notice.value = error ? { kind: 'err', text: error } : null
}

const menuFor = ref<string | null>(null)
const closeMenu = () => { menuFor.value = null }
onMounted(() => document.addEventListener('click', closeMenu))
onBeforeUnmount(() => document.removeEventListener('click', closeMenu))

function fmt(iso?: string | null) {
  return iso
    ? new Date(iso).toLocaleString('zh-CN', { hour12: false, year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit' })
    : '—'
}

/** 今年的日期省略年份 */
function short(iso?: string | null) {
  if (!iso) return '—'
  const d = new Date(iso)
  const pad = (n: number) => String(n).padStart(2, '0')
  const md = `${pad(d.getMonth() + 1)}-${pad(d.getDate())}`
  return d.getFullYear() === new Date().getFullYear() ? `${md} ${pad(d.getHours())}:${pad(d.getMinutes())}` : `${d.getFullYear()}-${md}`
}
</script>

<template>
  <header class="head head--section">
    <div class="head-row">
      <h1 class="title">文章</h1>
      <div class="head-actions">
        <RouterLink class="btn-ghost" to="/admin/content"><Icon name="git" :size="13" /> 内容仓库</RouterLink>
        <button v-if="repo" class="btn-primary" type="button" :disabled="busy" @click="syncNow">{{ busy ? '处理中…' : '立即同步' }}</button>
      </div>
    </div>
    <p v-if="repoChecked && !repo" class="banner">
      <Icon name="info" :size="13" />
      <span>尚未连接内容仓库。</span>
      <RouterLink class="banner-link" to="/admin/content">去连接 →</RouterLink>
    </p>
    <p v-else-if="lockedCount > 0" class="banner">
      <Icon name="info" :size="13" />
      <span><b>{{ lockedCount }}</b> 篇文章已锁定</span>
    </p>
    <p v-if="notice" class="notice" :data-kind="notice.kind"><Icon :name="notice.kind === 'ok' ? 'check' : 'info'" :size="13" /> {{ notice.text }}</p>
  </header>

  <section class="toolbar">
    <div class="filters" role="group" aria-label="文章状态">
      <button v-for="f in FILTERS" :key="f" class="filter" :aria-pressed="filter === f" type="button" @click="filter = f">
        {{ POST_STATUS_LABELS[f] }}
      </button>
    </div>
    <input v-model="q" type="search" class="search" aria-label="搜索文章" placeholder="搜索文章…" />
  </section>

  <p v-if="loading" class="muted">加载中…</p>
  <p v-else-if="error" class="err">{{ error }}</p>

  <div v-else-if="list.length" class="tbl-wrap">
    <table class="tbl">
      <thead>
        <tr>
          <th scope="col">标题</th>
          <th class="th-status">状态</th>
          <th class="th-cat">分类</th>
          <th class="th-tags">标签</th>
          <th class="th-time">更新</th>
          <th class="th-act"><span class="sr-only">操作</span></th>
        </tr>
      </thead>
      <tbody>
        <tr v-for="p in list" :key="p.id">
          <td>
            <div class="cell-title">
              <span class="title-line">
                <a v-if="siteUrl && isLive(p)" :href="`${siteUrl}/post/${encodeURIComponent(p.slug)}`" class="t-link" target="_blank" rel="noopener">{{ p.title }}</a>
                <span v-else class="t-link">{{ p.title }}</span>
                <span v-if="p.featured" class="changed" title="首页精选">精选</span>
              </span>
              <span class="slug">/{{ p.slug }} · <span class="source" :title="p.source.path">{{ p.source.path }}</span></span>
            </div>
          </td>
          <td>
            <span class="status" :data-status="p.lock ? 'locked' : p.status">{{ p.lock ? '已锁定' : POST_STATUS_LABELS[p.status] }}</span>
            <span v-if="p.status === 'scheduled'" class="dim schedule-at">{{ short(p.publishAt) }}</span>
            <span v-else-if="p.lock" class="dim schedule-at" :title="p.lock.reason ?? ''">{{ p.lock.reason || '紧急下线' }}</span>
          </td>
          <td class="td-cat">{{ p.category || '—' }}</td>
          <td class="td-tags" :title="p.tags.map((t) => '#' + t).join(' ')">
            {{ p.tags.length ? p.tags.map((t) => '#' + t).join('  ') : '—' }}
          </td>
          <td class="td-time" :title="`更新 ${fmt(p.updatedAt)}\n同步 ${fmt(p.source.syncedAt)}`">{{ short(p.updatedAt) }}</td>
          <td class="td-act">
            <div class="actions">
              <button class="op" type="button" @click="preview(p)">预览 <Icon name="external" :size="12" /></button>
              <div class="menu-anchor">
                <button class="op icon-only" type="button" aria-label="更多操作" :aria-expanded="menuFor === p.id"
                  @click.stop="menuFor = menuFor === p.id ? null : p.id">⋯</button>
                <ul v-if="menuFor === p.id" class="menu" role="menu" @click.stop>
                  <li v-if="repo && p.status !== 'removed'">
                    <a :href="editUrl(p)" target="_blank" rel="noopener" role="menuitem" @click="menuFor = null">
                      <Icon name="external" :size="12" /> 在仓库编辑
                    </a>
                  </li>
                  <li v-if="p.status !== 'removed' || p.lock">
                    <button type="button" role="menuitem" :class="{ danger: !p.lock }" :disabled="busy" @click="menuFor = null; toggleLock(p)">
                      {{ p.lock ? '解除锁定' : '紧急下线' }}
                    </button>
                  </li>
                </ul>
              </div>
            </div>
          </td>
        </tr>
      </tbody>
    </table>
  </div>
  <p v-else class="empty">{{ filter === 'active' && !q ? '暂无文章' : `未找到匹配文章（${total} 篇）` }}</p>
</template>

<style scoped src="./AdminPostsView.css"></style>
<style scoped>
.head-row { display: flex; justify-content: space-between; align-items: baseline; flex-wrap: wrap; gap: 0.65rem 1rem; }
.head-actions { display: flex; gap: 0.5rem; align-items: center; }
.notice { margin: 0.6rem 0 0; display: flex; align-items: center; gap: 0.4rem; font-size: 0.84rem; }
.notice[data-kind='ok'] { color: var(--accent); }
.notice[data-kind='err'] { color: var(--danger); }
.source { font-family: var(--font-code); font-size: 0.72rem; }
.status[data-status='removed'] { color: var(--text-soft); }
.status[data-status='removed']::before { background: var(--border-strong); }
.status[data-status='locked'] { color: var(--danger); }
.status[data-status='locked']::before { background: var(--danger); }
.schedule-at { display: block; font-size: 0.72rem; margin-top: 0.2rem; max-width: 10rem; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.menu a { display: flex; align-items: center; gap: 0.35rem; width: 100%; padding: 0.45rem 0.75rem; color: var(--text); text-decoration: none; font-size: 0.8rem; white-space: nowrap; }
.menu a:hover { background: var(--bg-soft); }
.menu button:disabled { opacity: 0.5; cursor: not-allowed; }
</style>
