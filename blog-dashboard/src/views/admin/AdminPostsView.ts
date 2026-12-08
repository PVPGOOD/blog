import { computed, onMounted, ref, watch } from 'vue'
import { fetchAdminPost, fetchAdminPosts, fetchContentRepository, lockPost, syncContentNow, unlockPost, type AdminPostDetail, type AdminPostSummary, type ContentRepository, type PostStatus } from '@/api/content'
import { formatApiError } from '@/api/http'
import { renderMarkdown } from '@blog/common'

/**
 * 文章（只读）：内容来自 Gitea 内容仓库，推送后由后端同步。
 *
 *   列表：状态、来源文件、最后同步；可按状态筛选、搜索
 *   预览：元数据 + 渲染后的正文；跳到 Gitea 编辑源文件
 *   紧急下线：不经过 Git 立即对公开隐藏，同步不会让它重新上线；解除锁定后立即重新同步
 */

export type PostStatusFilter = 'active' | PostStatus

export const POST_STATUS_LABELS: Record<PostStatusFilter, string> = {
  active: '全部',
  published: '已发布',
  draft: '草稿',
  scheduled: '定时',
  removed: '已删除',
}

export function useAdminPosts() {
  const list = ref<AdminPostSummary[]>([])
  const total = ref(0)
  const loading = ref(true)
  const error = ref('')
  const filter = ref<PostStatusFilter>('active')
  const q = ref('')
  const repo = ref<ContentRepository | null>(null)
  const repoChecked = ref(false)

  async function load() {
    loading.value = true
    error.value = ''
    try {
      const res = await fetchAdminPosts({
        status: filter.value === 'active' ? undefined : filter.value,
        q: q.value.trim() || undefined,
        pageSize: 100,
      })
      list.value = res.items
      total.value = res.total
    } catch (e) {
      error.value = formatApiError(e, '加载失败')
    } finally {
      loading.value = false
    }
  }

  async function loadRepository() {
    try {
      repo.value = await fetchContentRepository()
    } catch {
      repo.value = null
    } finally {
      repoChecked.value = true
    }
  }

  onMounted(() => {
    void load()
    void loadRepository()
  })
  watch(filter, load)
  let searchTimer: number | undefined
  watch(q, () => {
    window.clearTimeout(searchTimer)
    searchTimer = window.setTimeout(load, 250)
  })

  const lockedCount = computed(() => list.value.filter((p) => p.lock).length)

  /* ── Gitea 链接 ── */
  const encodePath = (path: string) => path.split('/').map(encodeURIComponent).join('/')
  const sourceUrl = (p: AdminPostSummary) =>
    repo.value ? `${repo.value.webUrl}/src/branch/${encodeURIComponent(repo.value.branch)}/${encodePath(p.source.path)}` : ''
  const editUrl = (p: AdminPostSummary) =>
    repo.value ? `${repo.value.webUrl}/_edit/${encodeURIComponent(repo.value.branch)}/${encodePath(p.source.path)}` : ''
  const commitUrl = (sha: string) => (repo.value ? `${repo.value.webUrl}/commit/${sha}` : '')

  /* ── 预览 ── */
  const drawerOpen = ref(false)
  const detail = ref<AdminPostDetail | null>(null)
  const detailLoading = ref(false)
  const detailError = ref('')
  const previewHtml = computed(() => (detail.value ? renderMarkdown(detail.value.contentMd) : ''))

  async function openPreview(p: AdminPostSummary) {
    drawerOpen.value = true
    detail.value = null
    detailError.value = ''
    detailLoading.value = true
    try {
      detail.value = await fetchAdminPost(p.id)
    } catch (e) {
      detailError.value = formatApiError(e, '加载失败')
    } finally {
      detailLoading.value = false
    }
  }

  function closePreview() {
    drawerOpen.value = false
  }

  /* ── 同步与紧急下线 ── */
  const busy = ref(false)
  const notice = ref<{ kind: 'ok' | 'err'; text: string } | null>(null)

  function replace(summary: AdminPostSummary) {
    const index = list.value.findIndex((x) => x.id === summary.id)
    if (index >= 0) list.value[index] = summary
    if (detail.value?.post.id === summary.id) detail.value = { ...detail.value, post: summary }
  }

  async function toggleLock(p: AdminPostSummary) {
    if (busy.value) return
    let reason: string | null = null
    if (!p.lock) {
      reason = window.prompt(
        `紧急下线「${p.title}」？\n\n文章会立即对公开隐藏，之后的同步也不会让它重新上线，直到解除锁定。\n如果是泄露了敏感信息，记得同时修改仓库里的文件，并轮换泄露的凭据。\n\n原因（可选）：`,
        '',
      )
      if (reason === null) return
    } else if (!window.confirm(`解除「${p.title}」的锁定？\n\n会立即重新同步，文章恢复为仓库中的状态（仓库里是发布状态就会重新上线）。`)) {
      return
    }

    busy.value = true
    notice.value = null
    try {
      const updated = p.lock ? await unlockPost(p.id) : await lockPost(p.id, reason ?? undefined)
      replace(updated)
      notice.value = { kind: 'ok', text: updated.lock ? `「${updated.title}」已紧急下线` : `「${updated.title}」已解除锁定` }
    } catch (e) {
      notice.value = { kind: 'err', text: formatApiError(e, '操作失败') }
    } finally {
      busy.value = false
    }
  }

  async function syncNow() {
    if (busy.value) return
    busy.value = true
    notice.value = null
    try {
      const run = await syncContentNow()
      notice.value = run.outcome === 'succeeded'
        ? { kind: 'ok', text: `同步完成：新增 ${run.added} · 更新 ${run.updated} · 下线 ${run.removed}` }
        : { kind: 'err', text: `同步失败（${run.errors.length} 个错误），详情见「内容仓库」页` }
      await load()
    } catch (e) {
      notice.value = { kind: 'err', text: formatApiError(e, '同步失败') }
    } finally {
      busy.value = false
    }
  }

  return {
    list, total, loading, error, filter, q, lockedCount, repo, repoChecked,
    sourceUrl, editUrl, commitUrl,
    drawerOpen, detail, detailLoading, detailError, previewHtml, openPreview, closePreview,
    busy, notice, toggleLock, syncNow,
  }
}
