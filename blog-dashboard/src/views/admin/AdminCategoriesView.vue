<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { RouterLink } from 'vue-router'
import { fetchAdminCategories, type CategoryStat } from '@/api/content'
import { formatApiError } from '@/api/http'

/** 分类是文章 front matter 的 category 字段：增删改都在内容仓库里完成，这里只看统计。 */
const list = ref<CategoryStat[]>([])
const loading = ref(true)
const error = ref('')

onMounted(async () => {
  try {
    list.value = await fetchAdminCategories()
  } catch (e) {
    error.value = formatApiError(e)
  } finally {
    loading.value = false
  }
})

function fmtDate(d: string | null): string {
  return d ? d.slice(0, 10) : '—'
}
</script>

<template>
  <header class="head">
    <h1 class="title">分类</h1>
    <p class="muted">
      分类来自文章 front matter 的 <code>category</code> 字段。要新建、重命名或合并分类，
      直接在内容仓库里修改对应文章并推送即可（可以在 Obsidian 里全局搜索 <code>category: 旧名</code> 批量替换）。
    </p>
  </header>

  <p v-if="loading" class="muted">加载中…</p>
  <p v-else-if="error" class="err">{{ error }}</p>

  <table v-else-if="list.length" class="tbl">
    <thead>
      <tr>
        <th>分类</th>
        <th class="num">文章数</th>
        <th class="num">已发布</th>
        <th>最近更新</th>
      </tr>
    </thead>
    <tbody>
      <tr v-for="c in list" :key="c.name">
        <td><span class="cat-name">{{ c.name }}</span></td>
        <td class="num">{{ c.postCount }}</td>
        <td class="num">{{ c.publishedCount }}</td>
        <td class="dim">{{ fmtDate(c.latestPostAt) }}</td>
      </tr>
    </tbody>
  </table>
  <p v-else class="empty">
    暂无分类。给文章的 front matter 加上 <code>category</code> 并推送后会出现在这里。
    <RouterLink to="/admin/content">内容仓库 →</RouterLink>
  </p>
</template>

<style scoped>
.muted { font-family: var(--font-display); font-size: 0.85rem; color: var(--text-muted); }
.muted code { font-family: var(--font-code); font-size: 0.8rem; padding: 0.05em 0.35em; background: var(--code-bg); border: 1px solid var(--border); border-radius: 3px; color: var(--accent); }

.tbl { width: 100%; border-collapse: collapse; font-family: var(--font-display); font-size: 0.86rem; }
.tbl th, .tbl td { padding: 0.55rem 0.6rem; text-align: left; border-bottom: 1px dashed var(--border); vertical-align: middle; }
.tbl th { font-size: 0.74rem; letter-spacing: 0.04em; color: var(--text-soft); text-transform: uppercase; font-weight: 600; background: var(--bg-soft); }
.tbl .num { text-align: right; font-variant-numeric: tabular-nums; }
.th-act { width: 280px; text-align: right; }
.cat-name { font-weight: 600; color: var(--text); }
.dim { color: var(--text-soft); }

.td-act { text-align: right; }
.op { margin-left: 0.3rem; }

.empty {
  margin-top: 1rem; padding: 2rem 1rem;
  border: 1px dashed var(--border); border-radius: var(--radius);
  text-align: center; font-family: var(--font-display); color: var(--text-soft);
}
.empty code { font-family: var(--font-code); font-size: 0.8rem; padding: 0.05em 0.35em; background: var(--code-bg); border: 1px solid var(--border); border-radius: 3px; color: var(--accent); }

/* dialog */
.mask {
  position: fixed; inset: 0; z-index: 900;
  background: rgba(0, 0, 0, 0.45); backdrop-filter: blur(4px);
  display: flex; align-items: center; justify-content: center;
}
.dialog {
  width: min(480px, 96vw);
  background: var(--bg);
  border: 1px solid var(--border-strong);
  border-radius: var(--radius);
  font-family: var(--font-display);
  box-shadow: var(--shadow-lg);
}
.d-head { display: flex; align-items: center; justify-content: space-between; padding: 0.85rem 1.1rem; border-bottom: 1px dashed var(--border); }
.d-title { margin: 0; font-size: 1rem; font-weight: 700; color: var(--text); }
.d-close {
  display: inline-flex; align-items: center; justify-content: center;
  width: 30px; height: 30px; border-radius: 8px;
  background: transparent; border: 1px solid var(--border); color: var(--text-muted); cursor: pointer;
}
.d-close:hover { color: var(--accent); border-color: var(--accent); }
.d-body { padding: 0.85rem 1.1rem; display: flex; flex-direction: column; gap: 0.6rem; }
.d-tip { margin: 0; font-size: 0.85rem; color: var(--text-muted); line-height: 1.6; }
.d-tip b { color: var(--accent); font-variant-numeric: tabular-nums; }
.d-input {
  padding: 0.5rem 0.75rem;
  background: var(--bg-elev-strong); border: 1px solid var(--border);
  border-radius: 6px; color: var(--text);
  font-family: var(--font-display); font-size: 0.92rem;
}
.d-input:focus { outline: none; border-color: var(--accent); }
.d-err { color: var(--danger); font-size: 0.82rem; margin: 0; }

.d-foot { display: flex; gap: 0.5rem; justify-content: flex-end; padding: 0.7rem 1.1rem; border-top: 1px dashed var(--border); }

.fade-enter-active, .fade-leave-active { transition: opacity 200ms ease; }
.fade-enter-from, .fade-leave-to { opacity: 0; }
</style>
