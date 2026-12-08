import { ApiError, voteComment, type ApiComment, type CreateCommentBody } from '@/api/client'

/*
 * 文章评论（useComments）与留言板（useGuestbook）共用的评论模型：两者都是 /api/comments，只是 scope 与层级不同。
 */

export type Vote = 'like' | 'dislike'

/** 界面上的一条评论：文章评论的楼层、楼中回复、留言板条目都在它的基础上扩展 */
export interface CommentView {
  /** 服务器 GUID：删除、投票、回复都用它 */
  serverId: string

  author: string
  website?: string
  avatarUrl?: string

  content: string
  contentHtml: string
  createdAt: string

  likes: number
  dislikes: number
  myVote: Vote | null

  isAuthor: boolean
  isRegistered: boolean
  canDelete: boolean
  /** 待审核：只有作者本人能看到 */
  isPending: boolean
}

export function toCommentView(c: ApiComment): CommentView {
  return {
    serverId: c.id,
    author: c.authorName,
    website: c.authorWebsite ?? undefined,
    avatarUrl: c.authorAvatarUrl ?? undefined,
    content: c.contentMd,
    contentHtml: c.contentHtml,
    createdAt: c.createdAt,
    likes: c.likeCount,
    dislikes: c.dislikeCount,
    myVote: c.myVote ?? null,
    isAuthor: c.isAuthor,
    isRegistered: c.isRegistered,
    canDelete: c.canDelete,
    isPending: c.isPending,
  }
}

/** 按创建时间从早到晚 */
export function byCreatedAt(a: ApiComment, b: ApiComment): number {
  return +new Date(a.createdAt) - +new Date(b.createdAt)
}

/** 表单内容 → 创建评论的请求体。登录用户不填昵称和邮箱，此时不带访客字段（后端用账号身份）。 */
export function newCommentBody(
  scope: string,
  payload: { author: string; email?: string; website?: string; content: string },
  parentId?: string,
): CreateCommentBody {
  const isLoggedIn = !payload.author && !payload.email
  return {
    scope,
    parentId,
    guestName: isLoggedIn ? undefined : payload.author,
    guestEmail: isLoggedIn ? undefined : (payload.email || undefined),
    guestWebsite: isLoggedIn ? undefined : payload.website,
    contentMd: payload.content,
  }
}

/** 投票并写回服务端返回的计数；再选一次同一个选项表示取消。失败时静默，不打断浏览。 */
export async function toggleVote(target: CommentView, choice: Vote): Promise<void> {
  try {
    const r = await voteComment(target.serverId, target.myVote === choice ? 'none' : choice)
    target.likes = r.likeCount
    target.dislikes = r.dislikeCount
    target.myVote = r.myVote
  } catch {
    /* 静默 */
  }
}

/** 接口错误 → 带中文提示的 Error */
export function toError(e: unknown, fallback: string): Error {
  if (e instanceof ApiError || e instanceof Error) return new Error(e.message || fallback)
  return new Error(fallback)
}
