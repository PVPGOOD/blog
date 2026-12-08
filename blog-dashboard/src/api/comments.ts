/* 评论审核 */
import { type Paged, request } from './http'

/* ============== 评论审核 ============== */

export type CommentStatus = 'visible' | 'pending' | 'hidden' | 'spam' | 'deleted'

export interface AdminComment {
  id: string
  scope: string
  parentId?: string | null
  threadRootId?: string | null
  userId?: string | null
  guestName?: string | null
  guestEmail?: string | null
  guestWebsite?: string | null
  contentMd: string
  status: CommentStatus
  likeCount: number
  dislikeCount: number
  createdAt: string
  editedAt?: string | null
  deletedAt?: string | null
  ipHash?: string | null
  userAgent?: string | null
  anonToken?: string | null
  allowedActions: Array<'approve' | 'hide' | 'show' | 'markSpam'>
}

interface AdminCommentDto extends Omit<AdminComment, 'guestName' | 'threadRootId' | 'editedAt' | 'anonToken'> {
  authorName: string
}

const toAdminComment = (c: AdminCommentDto): AdminComment => ({
  ...c,
  guestName: c.userId ? null : c.authorName,
  threadRootId: null,
  editedAt: null,
  anonToken: null,
})

export async function fetchAdminComments(status?: string, page = 1, pageSize = 30) {
  const usp = new URLSearchParams({ page: String(page), pageSize: String(pageSize) })
  if (status) usp.set('status', status)
  const res = await request<Paged<AdminCommentDto>>(`/api/admin/comments?${usp.toString()}`)
  return { ...res, items: res.items.map(toAdminComment) }
}

const MODERATION_ROUTES = { approve: 'approve', hide: 'hide', show: 'show', spam: 'mark-spam' } as const

export async function moderateComment(id: string, action: keyof typeof MODERATION_ROUTES) {
  return toAdminComment(await request<AdminCommentDto>(`/api/admin/comments/${id}/${MODERATION_ROUTES[action]}`, { method: 'POST' }))
}

/** 软删除：状态改为 deleted，取证字段保留 */
export const adminDeleteComment = (id: string) => request<void>(`/api/admin/comments/${id}`, { method: 'DELETE' })
