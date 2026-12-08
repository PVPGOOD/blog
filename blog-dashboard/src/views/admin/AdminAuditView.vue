<script setup lang="ts">
import { onMounted, ref, watch } from 'vue'
import { fetchAudit, type AuditRecord } from '@/api/audit'
import { formatApiError } from '@/api/http'

/**
 * 审计日志：两类记录
 *   - http：入口层审计阶段记录的写请求（谁、从哪个 IP、调用了哪个接口、结果状态码）
 *   - event：业务模块发出的领域事件（文章发布、评论审核、设置修改…）
 * 记录只追加，不可修改。
 */

const items = ref<AuditRecord[]>([])
const total = ref(0)
const page = ref(1)
const pageSize = 50
const loading = ref(true)
const error = ref('')
const action = ref('')
const targetType = ref('')

async function load() {
  loading.value = true
  error.value = ''
  try {
    const res = await fetchAudit({ action: action.value.trim() || undefined, targetType: targetType.value || undefined, page: page.value, pageSize })
    items.value = res.items
    total.value = res.total
  } catch (e) {
    error.value = formatApiError(e, '加载失败')
  } finally {
    loading.value = false
  }
}

let timer: ReturnType<typeof setTimeout> | undefined
watch([action, targetType], () => {
  clearTimeout(timer)
  timer = setTimeout(() => { page.value = 1; void load() }, 300)
})
watch(page, load)
onMounted(load)

const TARGETS = ['', 'post', 'comment', 'link', 'page', 'media', 'site', 'token']

function fmt(iso: string) {
  return iso.slice(0, 19).replace('T', ' ')
}
</script>

<template>
  <header class="head">
    <h1 class="title">审计日志</h1>
    <p class="muted">共 {{ total }} 条。http = 入口层记录的写请求；event = 业务模块产生的领域事件。</p>
  </header>

  <section class="toolbar">
    <input v-model="action" type="search" class="search" placeholder="动作前缀，如 post. / comment.moderate" />
    <select v-model="targetType" class="select">
      <option v-for="t in TARGETS" :key="t" :value="t">{{ t || '全部对象' }}</option>
    </select>
  </section>

  <p v-if="loading" class="muted">加载中…</p>
  <p v-else-if="error" class="err">{{ error }}</p>

  <table v-else-if="items.length" class="tbl">
    <thead>
      <tr>
        <th>时间</th>
        <th>来源</th>
        <th>操作者</th>
        <th>动作</th>
        <th>对象</th>
        <th>摘要 / 请求</th>
        <th>状态</th>
      </tr>
    </thead>
    <tbody>
      <tr v-for="r in items" :key="r.id">
        <td class="dim mono">{{ fmt(r.occurredAt) }}</td>
        <td><span class="badge" :data-source="r.source">{{ r.source }}</span></td>
        <td>{{ r.actorName ?? r.actorKind }}</td>
        <td class="mono">{{ r.action }}</td>
        <td class="mono dim">{{ r.targetType ?? '—' }}<template v-if="r.targetId"> · {{ r.targetId.slice(0, 12) }}</template></td>
        <td class="dim">{{ r.summary ?? (r.method ? `${r.method} ${r.path}` : '—') }}</td>
        <td :class="{ bad: (r.statusCode ?? 200) >= 400 }">{{ r.statusCode ?? '—' }}</td>
      </tr>
    </tbody>
  </table>
  <p v-else class="empty">没有记录。</p>

  <nav v-if="total > pageSize" class="pager">
    <button class="op" type="button" :disabled="page <= 1" @click="page--">上一页</button>
    <span class="dim">{{ page }} / {{ Math.ceil(total / pageSize) }}</span>
    <button class="op" type="button" :disabled="page * pageSize >= total" @click="page++">下一页</button>
  </nav>
</template>

<style scoped>
.toolbar { display: flex; gap: 0.6rem; margin: 0 0 0.9rem; flex-wrap: wrap; }
.search, .select {
  padding: 0.4rem 0.7rem;
  border: 1px solid var(--border-strong);
  border-radius: var(--radius);
  background: var(--bg-elev);
  color: var(--text);
  font: inherit;
  font-size: 0.85rem;
}
.search { min-width: 18rem; }
.tbl { width: 100%; border-collapse: collapse; font-size: 0.82rem; }
.tbl th, .tbl td { text-align: left; padding: 0.45rem 0.5rem; border-bottom: 1px dashed var(--border); vertical-align: top; }
.tbl th { font-size: 0.72rem; color: var(--text-muted); font-weight: 600; }
.mono { font-family: var(--font-code); }
.dim { color: var(--text-muted); }
.bad { color: var(--danger); font-weight: 600; }
.badge { font-size: 0.68rem; padding: 0.05rem 0.45rem; border-radius: 999px; border: 1px solid var(--border-strong); }
.badge[data-source='event'] { color: var(--accent); border-color: var(--accent); }
.pager { display: flex; gap: 0.8rem; align-items: center; margin-top: 1rem; }
.empty { color: var(--text-muted); }
</style>
