<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue'
import { RouterLink } from 'vue-router'
import { Icon } from '@blog/common/components'
import { POST_STATUS_LABELS, useAdminPosts, type PostStatusFilter } from './AdminPostsView'
import { type AdminPostSummary } from '@/api/content'

const {
  list, total, loading, error, filter, q, lockedCount, repo, repoChecked,
  sourceUrl, editUrl, commitUrl,
  drawerOpen, detail, detailLoading, detailError, previewHtml, openPreview, closePreview,
  busy, notice, toggleLock, syncNow,
} = useAdminPosts()

const FILTERS: PostStatusFilter[] = ['active', 'published', 'draft', 'scheduled', 'removed']
const siteUrl = (import.meta.env.VITE_SITE_URL || '').replace(/\/$/, '')

const isLive = (p: AdminPostSummary) => p.status === 'published' && !p.lock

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
  <header class="head">
    <div class="head-row">
      <div>
        <h1 class="title">文章</h1>
        <p class="muted">文章来自内容仓库：在 Obsidian 里写，推送后自动同步。这里只能预览和紧急下线。</p>
      </div>
      <div class="head-actions">
        <RouterLink class="btn-ghost" to="/admin/content"><Icon name="git" :size="13" /> 内容仓库</RouterLink>
        <button v-if="repo" class="btn-primary" type="button" :disabled="busy" @click="syncNow">{{ busy ? '处理中…' : '立即同步' }}</button>
      </div>
    </div>
    <p v-if="repoChecked && !repo" class="banner">
      <Icon name="info" :size="13" />
      <span>还没有连接内容仓库，文章无法同步。</span>
      <RouterLink class="banner-link" to="/admin/content">去连接 →</RouterLink>
    </p>
    <p v-else-if="lockedCount > 0" class="banner">
      <Icon name="info" :size="13" />
      <span>有 <b>{{ lockedCount }}</b> 篇文章处于紧急下线状态，解除锁定前不会重新上线。</span>
    </p>
    <p v-if="notice" class="notice" :data-kind="notice.kind"><Icon :name="notice.kind === 'ok' ? 'check' : 'info'" :size="13" /> {{ notice.text }}</p>
  </header>

  <section class="toolbar">
    <div class="filters">
      <button v-for="f in FILTERS" :key="f" class="filter" :class="{ active: filter === f }" type="button" @click="filter = f">
        {{ POST_STATUS_LABELS[f] }}
      </button>
    </div>
    <input v-model="q" type="search" class="search" placeholder="搜索标题 / slug / 文件路径…" />
  </section>

  <p v-if="loading" class="muted">加载中…</p>
  <p v-else-if="error" class="err">{{ error }}</p>

  <div v-else-if="list.length" class="tbl-wrap">
    <table class="tbl">
      <thead>
        <tr>
          <th class="th-title">标题</th>
          <th class="th-status">状态</th>
          <th class="th-cat">分类</th>
          <th class="th-tags">标签</th>
          <th class="th-time">更新</th>
          <th class="th-act"><span class="sr-only">操作</span></th>
        </tr>
      </thead>
      <tbody>
        <!-- 单元格本身保持 table-cell，弹性布局放在内层容器，否则各列高度与分隔线会错位 -->
        <tr v-for="p in list" :key="p.id" @dblclick="openPreview(p)">
          <td>
            <div class="cell-title">
              <span class="title-line">
                <a v-if="isLive(p)" :href="`${siteUrl}/post/${p.slug}`" class="t-link" target="_blank" rel="noopener">{{ p.title }}</a>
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
              <button class="op" type="button" @click="openPreview(p)">预览</button>
              <div class="menu-anchor">
                <button class="op icon-only" type="button" aria-label="更多操作" :aria-expanded="menuFor === p.id"
                  @click.stop="menuFor = menuFor === p.id ? null : p.id">⋯</button>
                <ul v-if="menuFor === p.id" class="menu" role="menu" @click.stop>
                  <li v-if="repo && p.status !== 'removed'">
                    <a :href="editUrl(p)" target="_blank" rel="noopener" role="menuitem" @click="menuFor = null">
                      <Icon name="external" :size="12" /> 在 Gitea 编辑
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
  <p v-else class="empty">
    <template v-if="filter === 'active' && !q">还没有文章。在内容仓库的 <code>posts/</code> 下写好文章并推送后会出现在这里。</template>
    <template v-else>没有匹配的文章。共 {{ total }} 篇。</template>
  </p>

  <!-- ============== 预览抽屉 ============== -->
  <Transition name="drawer">
    <div v-if="drawerOpen" class="drawer-mask" @click.self="closePreview">
      <aside class="drawer" role="dialog" :aria-label="`预览 ${detail?.post.title ?? ''}`">
        <header class="drawer-head">
          <div class="drawer-title-row">
            <span v-if="detail" class="drawer-tag" :data-status="detail.post.lock ? 'locked' : detail.post.status">
              {{ detail.post.lock ? '已锁定' : POST_STATUS_LABELS[detail.post.status] }}
            </span>
            <h2 class="drawer-title">{{ detail?.post.title ?? '预览' }}</h2>
          </div>
          <button class="drawer-close" type="button" title="关闭" @click="closePreview">
            <Icon name="reset" :size="14" />
          </button>
        </header>

        <p v-if="detailLoading" class="drawer-loading">加载中…</p>
        <p v-else-if="detailError" class="err drawer-loading">{{ detailError }}</p>

        <div v-else-if="detail" class="drawer-body">
          <p v-if="detail.post.lock" class="banner locked">
            <Icon name="info" :size="13" />
            <span>紧急下线于 {{ fmt(detail.post.lock.lockedAt) }}<template v-if="detail.post.lock.reason">：{{ detail.post.lock.reason }}</template>。解除锁定前不会重新上线。</span>
          </p>

          <dl class="meta">
            <dt>地址</dt>
            <dd>
              <a v-if="isLive(detail.post)" :href="`${siteUrl}/post/${detail.post.slug}`" target="_blank" rel="noopener">/post/{{ detail.post.slug }}</a>
              <span v-else>/post/{{ detail.post.slug }}</span>
              <span v-if="detail.redirectFrom.length" class="dim">（旧地址：{{ detail.redirectFrom.join('、') }}）</span>
            </dd>
            <dt>{{ detail.post.status === 'scheduled' ? '定时' : '发布' }}</dt>
            <dd>{{ fmt(detail.post.status === 'scheduled' ? detail.post.publishAt : detail.post.publishedAt) }} · 更新 {{ fmt(detail.post.updatedAt) }} · 约 {{ detail.readingMinutes }} 分钟</dd>
            <dt>分类 / 标签</dt>
            <dd>{{ detail.post.category || '—' }} · {{ detail.post.tags.length ? detail.post.tags.map((t) => '#' + t).join(' ') : '无标签' }}</dd>
            <dt>摘要</dt>
            <dd>{{ detail.summary }}</dd>
            <dt>来源</dt>
            <dd>
              <a v-if="repo" :href="sourceUrl(detail.post)" target="_blank" rel="noopener"><code>{{ detail.post.source.path }}</code></a>
              <code v-else>{{ detail.post.source.path }}</code>
              · 提交
              <a v-if="repo" :href="commitUrl(detail.post.source.commit)" target="_blank" rel="noopener"><code>{{ detail.post.source.commit.slice(0, 8) }}</code></a>
              <code v-else>{{ detail.post.source.commit.slice(0, 8) }}</code>
              · 同步于 {{ fmt(detail.post.source.syncedAt) }}
            </dd>
            <template v-if="detail.seo.seoTitle || detail.seo.seoDescription || detail.seo.canonicalOverride || detail.seo.noIndex">
              <dt>SEO</dt>
              <dd>
                <span v-if="detail.seo.noIndex" class="changed">noindex</span>
                {{ [detail.seo.seoTitle, detail.seo.seoDescription, detail.seo.canonicalOverride].filter(Boolean).join(' · ') }}
              </dd>
            </template>
          </dl>

          <img v-if="detail.coverImageUrl" class="cover" :src="detail.coverImageUrl" alt="封面" referrerpolicy="no-referrer" />
          <p v-if="detail.subtitle" class="subtitle">{{ detail.subtitle }}</p>
          <article class="md-preview markdown" v-html="previewHtml" />

          <footer class="drawer-foot">
            <a v-if="repo && detail.post.status !== 'removed'" class="btn-ghost" :href="editUrl(detail.post)" target="_blank" rel="noopener">
              <Icon name="external" :size="13" /> 在 Gitea 编辑
            </a>
            <span class="spacer" />
            <button
              v-if="detail.post.status !== 'removed' || detail.post.lock"
              type="button"
              :class="detail.post.lock ? 'btn-primary' : 'btn-ghost danger'"
              :disabled="busy"
              @click="toggleLock(detail.post)"
            >{{ detail.post.lock ? '解除锁定' : '紧急下线' }}</button>
          </footer>
        </div>
      </aside>
    </div>
  </Transition>
</template>

<style scoped src="./AdminPostsView.css"></style>
<style scoped>
.head-row { display: flex; justify-content: space-between; align-items: flex-start; gap: 1rem; }
.head-actions { display: flex; gap: 0.5rem; align-items: center; flex-shrink: 0; }
.head-actions .btn-ghost { display: inline-flex; align-items: center; gap: 0.35rem; text-decoration: none; }
.notice { margin: 0.6rem 0 0; display: flex; align-items: center; gap: 0.4rem; font-size: 0.84rem; }
.notice[data-kind='ok'] { color: var(--accent); }
.notice[data-kind='err'] { color: var(--danger); }
.source { font-family: var(--font-code); font-size: 0.72rem; }
.status[data-status='removed'] { color: var(--text-soft); }
.status[data-status='removed']::before { background: var(--border-strong); }
.status[data-status='locked'] { color: var(--danger); }
.status[data-status='locked']::before { background: var(--danger); }
.drawer-tag[data-status='scheduled'] { color: var(--info); border-color: var(--info); }
.drawer-tag[data-status='removed'] { color: var(--text-muted); border-color: var(--border-strong); }
.drawer-tag[data-status='locked'] { color: var(--danger); border-color: var(--danger); }
.schedule-at { display: block; font-size: 0.72rem; margin-top: 0.2rem; max-width: 10rem; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.menu a { display: flex; align-items: center; gap: 0.35rem; width: 100%; padding: 0.45rem 0.75rem; color: var(--text); text-decoration: none; font-size: 0.8rem; white-space: nowrap; }
.menu a:hover { background: var(--bg-soft); }
.menu button:disabled { opacity: 0.5; cursor: not-allowed; }
.meta { display: grid; grid-template-columns: max-content 1fr; gap: 0.45rem 1rem; margin: 0 0 1rem; font-size: 0.84rem; }
.meta dt { color: var(--text-soft); }
.meta dd { margin: 0; min-width: 0; word-break: break-word; }
.meta a { color: var(--accent); }
.meta code { font-family: var(--font-code); font-size: 0.78rem; }
.cover { display: block; max-width: 100%; max-height: 280px; border-radius: 8px; margin: 0 0 0.8rem; object-fit: cover; }
.subtitle { margin: 0 0 0.6rem; color: var(--text-muted); font-size: 0.95rem; }
.banner.locked { color: var(--danger); border-color: var(--danger); }
.spacer { flex: 1; }
.drawer-foot a.btn-ghost { display: inline-flex; align-items: center; gap: 0.35rem; text-decoration: none; }
.btn-ghost.danger:hover { border-color: var(--danger); }
code { font-family: var(--font-code); }
</style>
