<script setup lang="ts">
import { onMounted, ref, watch } from 'vue'
import { adminDeleteComment, fetchAdminComments, moderateComment, type AdminComment } from '@/api/comments'
import { Icon } from '@blog/common/components'
import { refreshPending } from '@/composables/usePendingCounts'

const items = ref<AdminComment[]>([])
const loading = ref(true)
const error = ref('')
const status = ref<'all' | 'visible' | 'hidden' | 'spam' | 'pending' | 'deleted'>('all')
const total = ref(0)
const expanded = ref<Record<string, boolean>>({})

async function load() {
  loading.value = true
  error.value = ''
  try {
    const r = await fetchAdminComments(status.value === 'all' ? undefined : status.value, 1, 100)
    items.value = r.items
    total.value = r.total
  } catch (e) {
    error.value = (e as Error).message
  } finally {
    loading.value = false
  }
}

watch(status, load)
onMounted(load)

async function setStatus(c: AdminComment, action: 'approve' | 'hide' | 'show' | 'spam') {
  try {
    const r = await moderateComment(c.id, action)
    Object.assign(c, r)
    refreshPending()
  } catch (e) {
    error.value = (e as Error).message
  }
}

async function onDelete(c: AdminComment) {
  if (!confirm('确认删除此评论？删除为软删除，取证字段会保留。')) return
  try {
    await adminDeleteComment(c.id)
    c.status = 'deleted'
    c.deletedAt = new Date().toISOString()
  } catch (e) {
    error.value = (e as Error).message
  }
}

function targetOf(scope: string): string {
  if (scope === 'guestbook') return '留言板'
  if (scope.startsWith('post:')) return scope.slice(5)
  return scope
}

function fmtTime(iso: string): string {
  return iso.replace('T', ' ').slice(0, 19)
}
</script>

<template>
  <header class="head">
    <h1 class="title">评论 · 取证留档</h1>
    <p class="muted">
      总数 {{ total }}。所有评论原始数据（IP / UA / 内容 / 邮箱 / Anon Token）一律 DB 留档不清除，
      删除只影响公开可见性。命中内容审查「待审核」词的评论会进入待审，通过后才公开。
    </p>
  </header>

  <section class="filters">
    <button
      v-for="s in ['all', 'visible', 'deleted', 'hidden', 'spam', 'pending'] as const"
      :key="s"
      class="filter"
      :class="{ active: status === s }"
      type="button"
      @click="status = s"
    >
      {{ ({ all: '全部', visible: '可见', deleted: '已删除', hidden: '隐藏', spam: 'Spam', pending: '待审' } as Record<string, string>)[s] }}
    </button>
  </section>

  <p v-if="loading" class="muted">加载中…</p>
  <p v-else-if="error" class="err">{{ error }}</p>

  <section v-else-if="items.length" class="list">
    <article v-for="c in items" :key="c.id" class="row">
      <header class="meta">
        <span class="badge" :data-status="c.status">{{ c.status }}</span>
        <span class="target">{{ targetOf(c.scope) }}</span>
        <span class="dim">·</span>
        <span class="author">
          {{ c.guestName ?? '注册用户' }}
          <span v-if="c.guestEmail" class="email">{{ c.guestEmail }}</span>
        </span>
        <span class="dim">·</span>
        <span class="time">{{ fmtTime(c.createdAt) }}</span>
        <span v-if="c.deletedAt" class="dim">·</span>
        <span v-if="c.deletedAt" class="time deleted-at">删于 {{ fmtTime(c.deletedAt) }}</span>
      </header>

      <p class="content" :class="{ tombstoned: c.status === 'deleted' }">{{ c.contentMd || '（内容已清空 / 始为空）' }}</p>

      <!-- 取证字段：默认折叠 -->
      <button
        class="forensics-toggle"
        type="button"
        @click="expanded[c.id] = !expanded[c.id]"
      >
        <Icon name="info" :size="12" />
        <span>{{ expanded[c.id] ? '收起取证字段' : '取证字段' }}</span>
      </button>
      <dl v-if="expanded[c.id]" class="forensics">
        <dt>ID</dt><dd class="mono">{{ c.id }}</dd>
        <dt>thread</dt><dd class="mono">{{ c.threadRootId ?? '—' }}</dd>
        <dt>parent</dt><dd class="mono">{{ c.parentId ?? '—' }}</dd>
        <dt>userId</dt><dd class="mono">{{ c.userId ?? '—' }}</dd>
        <dt>email</dt><dd>{{ c.guestEmail ?? '—' }}</dd>
        <dt>website</dt><dd>{{ c.guestWebsite ?? '—' }}</dd>
        <dt>IP hash</dt><dd class="mono">{{ c.ipHash ?? '—' }}</dd>
        <dt>UA</dt><dd class="mono break">{{ c.userAgent ?? '—' }}</dd>
        <dt>anon token</dt><dd class="mono">{{ c.anonToken ?? '—' }}</dd>
        <dt>created</dt><dd>{{ fmtTime(c.createdAt) }}</dd>
        <dt v-if="c.editedAt">edited</dt><dd v-if="c.editedAt">{{ fmtTime(c.editedAt) }}</dd>
        <dt v-if="c.deletedAt">deleted</dt><dd v-if="c.deletedAt">{{ fmtTime(c.deletedAt) }}</dd>
      </dl>

      <footer class="ops">
        <button v-if="c.allowedActions.includes('approve')" class="op" type="button" @click="setStatus(c, 'approve')">通过</button>
        <button v-if="c.allowedActions.includes('show')" class="op" type="button" @click="setStatus(c, 'show')">显示</button>
        <button v-if="c.allowedActions.includes('hide')" class="op" type="button" @click="setStatus(c, 'hide')">隐藏</button>
        <button v-if="c.allowedActions.includes('markSpam')" class="op" type="button" @click="setStatus(c, 'spam')">标记 Spam</button>
        <button v-if="c.status !== 'deleted'" class="op danger" type="button" @click="onDelete(c)">
          <Icon name="trash" :size="12" />
          删除
        </button>
      </footer>
    </article>
  </section>
  <p v-else class="empty">暂无评论。</p>
</template>

<style scoped>

.filters { display: inline-flex; gap: 0.3rem; margin: 0 0 0.85rem; flex-wrap: wrap; }
.filter {
  padding: 0.3rem 0.7rem;
  border-radius: 999px;
  background: transparent;
  border: 1px dashed var(--border-strong);
  color: var(--text-muted);
  font-family: var(--font-display);
  font-size: 0.78rem;
  cursor: pointer;
}
.filter.active {
  background: var(--accent-soft);
  border-color: var(--accent);
  border-style: solid;
  color: var(--accent);
}

.list {
  display: flex;
  flex-direction: column;
  gap: 0.6rem;
}
.row {
  padding: 0.85rem 1rem;
  background: var(--bg-elev);
  border: 1px solid var(--border);
  border-radius: var(--radius);
  display: flex;
  flex-direction: column;
  gap: 0.45rem;
  font-family: var(--font-display);
  font-size: 0.86rem;
}
.meta {
  display: flex;
  flex-wrap: wrap;
  gap: 0.35rem;
  align-items: center;
  font-size: 0.78rem;
  color: var(--text-soft);
}
.badge {
  padding: 0.05rem 0.5rem;
  border: 1px solid;
  border-radius: 999px;
  font-size: 0.7rem;
  font-weight: 600;
}
.badge[data-status='visible'] { color: var(--accent); border-color: var(--accent); background: var(--accent-soft); }
.badge[data-status='hidden'] { color: var(--text-muted); border-color: var(--border-strong); border-style: dashed; }
.badge[data-status='spam'] { color: var(--danger); border-color: var(--danger); background: var(--danger-soft); }
.badge[data-status='pending'] { color: var(--warn); border-color: var(--warn); background: var(--warn-soft); }
.badge[data-status='deleted'] {
  color: var(--text-soft);
  border-color: var(--border);
  background: var(--bg-soft);
  text-decoration: line-through;
  text-decoration-thickness: 1px;
}

/* 取证字段 */
.forensics-toggle {
  display: inline-flex;
  align-items: center;
  gap: 0.3rem;
  margin-top: 0.4rem;
  padding: 0.25rem 0.65rem;
  background: transparent;
  border: 1px dashed var(--border-strong);
  border-radius: 999px;
  color: var(--text-soft);
  font-family: var(--font-display);
  font-size: 0.74rem;
  cursor: pointer;
  transition: all var(--transition);
}
.forensics-toggle:hover {
  color: var(--accent);
  border-color: var(--accent);
  border-style: solid;
}
.forensics {
  display: grid;
  grid-template-columns: 88px 1fr;
  gap: 0.3rem 0.85rem;
  margin: 0.4rem 0 0;
  padding: 0.55rem 0.75rem;
  background: var(--code-bg);
  border: 1px solid var(--border);
  border-radius: 6px;
  font-family: var(--font-display);
  font-size: 0.78rem;
}
.forensics dt {
  color: var(--text-soft);
  letter-spacing: 0.04em;
  text-transform: uppercase;
  font-size: 0.7rem;
}
.forensics dd {
  margin: 0;
  color: var(--text-muted);
  word-break: break-word;
}
.forensics .mono {
  font-family: var(--font-code);
  color: var(--text);
}
.forensics .break { word-break: break-all; }

.deleted-at { color: var(--text-soft) !important; }
.tombstoned {
  color: var(--text-soft);
  font-style: italic;
}
.target { color: var(--text); font-weight: 600; }
.author { color: var(--text); }
.email { color: var(--text-soft); margin-left: 0.3rem; font-size: 0.72rem; }
.time, .ip { font-variant-numeric: tabular-nums; }
.dim { opacity: 0.5; }

.content {
  margin: 0;
  white-space: pre-wrap;
  color: var(--text);
  line-height: 1.7;
}

.ops {
  display: inline-flex;
  gap: 0.3rem;
  flex-wrap: wrap;
}

.empty {
  margin-top: 1rem;
  padding: 2rem 1rem;
  border: 1px dashed var(--border);
  border-radius: var(--radius);
  text-align: center;
  font-family: var(--font-display);
  color: var(--text-soft);
}
</style>
