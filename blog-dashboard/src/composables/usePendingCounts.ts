import { reactive } from 'vue'
import { fetchAdminStats } from '@/api/overview'

/** 侧边栏待办角标：待审评论 / 待审友链。切换页面、窗口回到前台、每分钟、审核操作后刷新。 */
const pending = reactive({ comments: 0, links: 0 })

let baseTitle = typeof document === 'undefined' ? '' : document.title
let inflight: Promise<void> | null = null

/** 标签页标题前缀待办数，切到别的标签页也能看到 */
export function setPageTitle(title?: string) {
  if (title !== undefined) baseTitle = title
  const total = pending.comments + pending.links
  document.title = total > 0 ? `(${total}) ${baseTitle}` : baseTitle
}

export function refreshPending(): Promise<void> {
  inflight ??= fetchAdminStats()
    .then((s) => {
      pending.comments = s.pendingComments
      pending.links = s.pendingLinks
      setPageTitle()
    })
    .catch(() => { /* 角标失败不打扰使用 */ })
    .finally(() => { inflight = null })
  return inflight
}

/** 登出后清空，避免登录页标题残留待办数 */
export function clearPending() {
  pending.comments = 0
  pending.links = 0
  setPageTitle()
}

export function usePendingCounts() {
  return pending
}
