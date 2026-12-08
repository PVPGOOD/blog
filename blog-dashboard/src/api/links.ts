/* 友链与分组 */
import { json, request } from './http'

/* ============== 友链 ============== */

export type LinkStatus = 'pending' | 'approved' | 'rejected'

/** 友链 rel（Google / Bing 链接标注规范） */
export type LinkRel = 'follow' | 'nofollow' | 'sponsored' | 'ugc'

export const LINK_REL_OPTIONS: Array<{ value: LinkRel; label: string; hint: string }> = [
  { value: 'follow', label: '正常关注', hint: '默认。搜索引擎会顺着链接发现、收录对方站点（rel="noopener"）' },
  { value: 'nofollow', label: 'nofollow', hint: '不为对方背书' },
  { value: 'sponsored', label: 'sponsored', hint: '赞助、付费或以交换为条件的链接' },
  { value: 'ugc', label: 'ugc', hint: '用户提交、未经审核的内容' },
]

/** 最近一次检查：status 为对方网站状态码（0 = 无法访问）；finalUrl 为跟随跳转后实际到达的地址 */
export interface LinkHealth {
  status: number
  error: string | null
  checkedAt: string
  finalUrl?: string | null
  /** 连续无法访问的次数，可访问时归零 */
  consecutiveFailures?: number
}

/** 自动隐藏：跳转到其他网站或连续多次无法访问时前台不展示，恢复正常后自动重新展示 */
export interface LinkSuspension {
  at: string
  reason: string
}

export interface AdminLink {
  id: string
  name: string
  url: string
  description?: string | null
  avatarUrl?: string | null
  groupId?: string | null
  status: LinkStatus
  contactEmail?: string | null
  applyMessage?: string | null
  sortOrder: number
  createdAt: string
  approvedAt?: string | null
  allowedActions: Array<'approve' | 'reject'>
  version: number
  rel: LinkRel
  health?: LinkHealth | null
  /** 检查时从对方首页自动识别的站点图标；avatarUrl 为空时用它作头像来源 */
  siteIconUrl?: string | null
  suspension?: LinkSuspension | null
  /** 缓存到本站的头像（/media/...），前台只展示它 */
  cachedAvatarUrl?: string | null
}

export interface AdminLinkUpsert {
  name: string
  url: string
  description?: string
  avatarUrl?: string
  groupId?: string | null
  contactEmail?: string
  /** 编辑时若与当前状态不同，保存后自动调用审批 / 拒绝动作 */
  status?: LinkStatus
  sortOrder?: number
  rel?: LinkRel
}

export const fetchAdminLinks = () => request<AdminLink[]>('/api/admin/links')

function linkBody(body: AdminLinkUpsert) {
  const { name, url, description, avatarUrl, groupId, contactEmail, sortOrder, rel } = body
  return { name, url, description, avatarUrl, groupId: groupId ?? null, contactEmail, sortOrder: sortOrder ?? 0, rel: rel ?? 'follow' }
}

export async function adminCreateLink(body: AdminLinkUpsert) {
  const created = await request<AdminLink>('/api/admin/links', json('POST', linkBody(body)))
  return body.status && body.status !== created.status ? applyLinkStatus(created, body.status) : created
}

export async function adminUpdateLink(id: string, body: AdminLinkUpsert) {
  const updated = await request<AdminLink>(`/api/admin/links/${id}`, json('PUT', linkBody(body)))
  return body.status && body.status !== updated.status ? applyLinkStatus(updated, body.status) : updated
}

function applyLinkStatus(link: AdminLink, status: LinkStatus) {
  if (status === 'approved') return approveLink(link.id)
  if (status === 'rejected') return rejectLink(link.id)
  return Promise.resolve(link)
}

export const approveLink = (id: string) => request<AdminLink>(`/api/admin/links/${id}/approve`, { method: 'POST' })
export const rejectLink = (id: string) => request<AdminLink>(`/api/admin/links/${id}/reject`, { method: 'POST' })
export const adminDeleteLink = (id: string) => request<void>(`/api/admin/links/${id}`, { method: 'DELETE' })
/** 立即检查对方网站是否可访问，并重新识别站点图标 */
export const checkLink = (id: string) => request<AdminLink>(`/api/admin/links/${id}/check`, { method: 'POST' })

export interface LinkGroupDto {
  id: string
  name: string
  description?: string | null
  coverImageUrl?: string | null
  sortOrder: number
  linkCount: number
  version: number
}

export interface UpsertLinkGroup {
  name: string
  description?: string
  coverImageUrl?: string
  sortOrder?: number
}

export const fetchAdminLinkGroups = () => request<LinkGroupDto[]>('/api/admin/link-groups')
export const adminCreateLinkGroup = (body: UpsertLinkGroup) => request<LinkGroupDto>('/api/admin/link-groups', json('POST', { ...body, sortOrder: body.sortOrder ?? 0 }))
export const adminUpdateLinkGroup = (id: string, body: UpsertLinkGroup) =>
  request<LinkGroupDto>(`/api/admin/link-groups/${id}`, json('PUT', { ...body, sortOrder: body.sortOrder ?? 0 }))

/** 删除分组；传 reassignTo 时先把组内友链迁到目标分组，否则后端置为未分组。 */
export async function adminDeleteLinkGroup(id: string, reassignTo?: string) {
  if (reassignTo) {
    const members = (await fetchAdminLinks()).filter((l) => l.groupId === id)
    for (const l of members) {
      await adminUpdateLink(l.id, {
        name: l.name, url: l.url, description: l.description ?? undefined, avatarUrl: l.avatarUrl ?? undefined,
        contactEmail: l.contactEmail ?? undefined, sortOrder: l.sortOrder, groupId: reassignTo,
      })
    }
  }
  return request<void>(`/api/admin/link-groups/${id}`, { method: 'DELETE' })
}

/* ============== 友链设置 ============== */

/** 是否接受友链申请：关闭后前台不展示申请入口，申请接口也会拒绝；已通过的友链照常展示 */
export interface LinkSettings {
  applyEnabled: boolean
}

export const fetchLinkSettings = () => request<LinkSettings>('/api/admin/links/settings')

export const updateLinkSettings = (settings: LinkSettings) =>
  request<LinkSettings>('/api/admin/links/settings', json('PUT', settings))
