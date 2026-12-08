import { computed, reactive } from 'vue'
import { createComment as apiCreateComment, deleteComment as apiDeleteComment, fetchComments, type ApiComment } from '@/api/client'
import { byCreatedAt, newCommentBody, toCommentView, toError, toggleVote, type CommentView, type Vote } from './commentModel'

/* ============================================================
 * 评论系统（接入后端 BlogApi）
 *
 * 结构上仍然维持"楼层 + 楼中楼"两层模型，便于前端组件复用：
 *   - Floor   = parentId 为 null 的根评论；自带递增 id 编号
 *   - Reply   = parentId 不为 null 的子评论；保留服务端 string id
 *
 * 服务端 scope：文章评论 → "post:<slug>"；留言板见 useGuestbook。字段转换与投票见 commentModel。
 *
 * 后端字段：CommentDto（见 src/api/client.ts）
 * ============================================================ */

/** 楼中回复：id 就是服务器 GUID */
export interface Reply extends CommentView {
  id: string
  /** 父级回复 id；null 表示直接挂在楼层根下 */
  parentId: string | null
  /** 楼层根 id */
  threadRootId: string
}

/** 楼层：根评论，id 是前端按时间顺序赋的楼号 */
export interface Floor extends CommentView {
  id: number
  postSlug: string
  replies: Reply[]
}

interface State {
  floors: Floor[]
  loaded: boolean
  loading: boolean
  error: string
}

const cache = new Map<string, State>()

function scopeOf(slug: string): string {
  return `post:${slug}`
}

function emptyState(): State {
  return reactive<State>({
    floors: [],
    loaded: false,
    loading: false,
    error: '',
  })
}

/** 把扁平的 ApiComment[] 重组为 Floor[] + Reply[]，并赋楼层号 */
function rebuild(items: ApiComment[]): Floor[] {
  // 楼层根：parentId 为 null 的；按 createdAt 升序，最早的是 #1 楼
  const roots = items.filter((c) => !c.parentId).sort(byCreatedAt)

  const childrenByRoot = new Map<string, ApiComment[]>()
  for (const c of items) {
    if (!c.parentId) continue
    const arr = childrenByRoot.get(c.threadRootId) ?? []
    arr.push(c)
    childrenByRoot.set(c.threadRootId, arr)
  }

  return roots.map((root, idx) => ({
    ...toCommentView(root),
    id: idx + 1,
    postSlug: root.scope.startsWith('post:') ? root.scope.slice(5) : root.scope,
    replies: (childrenByRoot.get(root.id) ?? [])
      .sort(byCreatedAt)
      .map<Reply>((c) => ({ ...toCommentView(c), id: c.id, parentId: c.parentId ?? null, threadRootId: c.threadRootId })),
  }))
}

/** 统计：每条评论 +1（含楼中楼） */
function countAll(floors: Floor[]): number {
  let n = 0
  for (const f of floors) n += 1 + f.replies.length
  return n
}

/** 用 Floor 楼号查 server id */
function findFloorByLocalId(state: State, localId: number): Floor | undefined {
  return state.floors.find((f) => f.id === localId)
}

function findReplyAcrossFloors(
  state: State,
  replyId: string
): { floor: Floor; reply: Reply } | undefined {
  for (const f of state.floors) {
    const r = f.replies.find((x) => x.id === replyId)
    if (r) return { floor: f, reply: r }
  }
  return undefined
}

/* ============== 主 hook ============== */

export function useComments(slug: string) {
  let state = cache.get(slug)
  if (!state) {
    state = emptyState()
    cache.set(slug, state)
    // 第一次创建就拉一次
    void refresh()
  }

  const floors = computed(() => state!.floors)
  const totalCount = computed(() => countAll(state!.floors))
  const loading = computed(() => state!.loading)
  const error = computed(() => state!.error)
  const loaded = computed(() => state!.loaded)

  async function refresh() {
    if (!state) return
    state.loading = true
    state.error = ''
    try {
      const r = await fetchComments(scopeOf(slug))
      state.floors = rebuild(r.items)
      state.loaded = true
    } catch (e) {
      state.error = (e as Error).message || '加载评论失败'
    } finally {
      state.loading = false
    }
  }

  async function addFloor(payload: {
    author: string
    email: string
    website?: string
    content: string
  }): Promise<Floor | null> {
    try {
      await apiCreateComment(newCommentBody(scopeOf(slug), payload))
      await refresh()
      return state!.floors[state!.floors.length - 1] ?? null
    } catch (e) {
      throw toError(e, '发表评论失败')
    }
  }

  async function addReply(
    floorLocalId: number,
    payload: {
      author: string
      email: string
      website?: string
      content: string
      parentId?: string
    }
  ): Promise<Reply | null> {
    const floor = findFloorByLocalId(state!, floorLocalId)
    if (!floor) return null

    // parentId：如果传了 reply 的 server id，就直接挂上；否则挂楼层根
    const parentServerId = payload.parentId || floor.serverId
    try {
      await apiCreateComment(newCommentBody(scopeOf(slug), payload, parentServerId))
      await refresh()
      const refreshed = state!.floors.find((f) => f.serverId === floor.serverId)
      return refreshed?.replies[refreshed.replies.length - 1] ?? null
    } catch (e) {
      throw toError(e, '回复失败')
    }
  }

  async function removeFloor(floorLocalId: number): Promise<boolean> {
    const floor = findFloorByLocalId(state!, floorLocalId)
    if (!floor) return false
    try {
      await apiDeleteComment(floor.serverId)
      await refresh()
      return true
    } catch (e) {
      throw toError(e, '删除评论失败')
    }
  }

  async function removeReply(_floorLocalId: number, replyId: string): Promise<boolean> {
    try {
      await apiDeleteComment(replyId)
      await refresh()
      return true
    } catch (e) {
      throw toError(e, '删除回复失败')
    }
  }

  return {
    floors,
    totalCount,
    loading,
    error,
    loaded,
    refresh,
    addFloor,
    addReply,
    removeFloor,
    removeReply,
  }
}

/* ============== 投票 ============== */

export function useCommentVotes(slug: string) {
  const state = cache.get(slug) ?? (() => {
    const s = emptyState()
    cache.set(slug, s)
    return s
  })()

  async function voteFloor(floorLocalId: number, choice: Vote) {
    const floor = findFloorByLocalId(state, floorLocalId)
    if (floor) await toggleVote(floor, choice)
  }

  async function voteReply(replyId: string, choice: Vote) {
    const found = findReplyAcrossFloors(state, replyId)
    if (found) await toggleVote(found.reply, choice)
  }

  return { voteFloor, voteReply }
}
