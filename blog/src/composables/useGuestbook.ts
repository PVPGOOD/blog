import { computed, reactive } from 'vue'
import { createComment as apiCreateComment, deleteComment as apiDeleteComment, fetchComments, type ApiComment } from '@/api/client'
import { byCreatedAt, newCommentBody, toCommentView, toError, toggleVote, type CommentView } from './commentModel'

/* ============================================================
 * 留言板（接入后端 BlogApi）
 *
 * 复用 /api/comments，scope = "guestbook"。
 * 留言板是扁平结构：所有留言都是 parentId = null 的根评论。
 * 字段转换、投票与文章评论共用（commentModel）。entry.id 是按时间顺序的编号（界面上的 #1、#2…），
 * 删除、投票用 serverId。
 * ============================================================ */

const SCOPE = 'guestbook'

export interface GuestEntry extends CommentView {
  /** 按时间顺序的编号，仅用于显示 */
  id: number
}

interface State {
  entries: GuestEntry[]
  loaded: boolean
  loading: boolean
  error: string
}

const state = reactive<State>({
  entries: [],
  loaded: false,
  loading: false,
  error: '',
})

let firstLoadStarted = false

function rebuild(items: ApiComment[]): GuestEntry[] {
  // 留言板只展示根评论（parentId 为 null）；如果有人误用了 reply 也忽略
  return items
    .filter((c) => !c.parentId)
    .sort(byCreatedAt)
    .map((c, i) => ({ ...toCommentView(c), id: i + 1 }))
}

async function refresh() {
  state.loading = true
  state.error = ''
  try {
    const r = await fetchComments(SCOPE)
    state.entries = rebuild(r.items)
    state.loaded = true
  } catch (e) {
    state.error = (e as Error).message || '加载留言失败'
  } finally {
    state.loading = false
  }
}

export function useGuestbook() {
  if (!firstLoadStarted) {
    firstLoadStarted = true
    void refresh()
  }

  const entries = computed(() => state.entries)
  const totalCount = computed(() => state.entries.length)

  async function addEntry(payload: {
    author: string
    email?: string
    website?: string
    content: string
  }): Promise<GuestEntry | null> {
    try {
      await apiCreateComment(newCommentBody(SCOPE, payload))
      await refresh()
      return state.entries[state.entries.length - 1] ?? null
    } catch (e) {
      throw toError(e, '发布留言失败')
    }
  }

  async function removeEntry(localId: number): Promise<boolean> {
    const entry = state.entries.find((e) => e.id === localId)
    if (!entry) return false
    try {
      await apiDeleteComment(entry.serverId)
      await refresh()
      return true
    } catch (e) {
      throw toError(e, '删除留言失败')
    }
  }

  return {
    entries,
    totalCount,
    loaded: computed(() => state.loaded),
    loading: computed(() => state.loading),
    error: computed(() => state.error),
    refresh,
    addEntry,
    removeEntry,
  }
}

export function useGuestbookVotes() {
  /** 留言板只有「喜欢」：再点一次取消 */
  async function vote(localId: number) {
    const e = state.entries.find((x) => x.id === localId)
    if (e) await toggleVote(e, 'like')
  }

  return { vote }
}

/** 当前 entry 是否可删（由后端 canDelete 决定）。供视图层语义化调用。 */
export function isOwnEntry(entry: GuestEntry): boolean {
  return entry.canDelete
}
