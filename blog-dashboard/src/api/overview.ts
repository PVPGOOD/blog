/* 后台概览统计 */
import { request } from './http'

/* ============== 统计概览 ============== */

export interface ApiStats {
  totalPosts: number
  publishedPosts: number
  draftPosts: number
  scheduledPosts: number
  totalComments: number
  pendingComments: number
  pendingLinks: number
  totalMedia: number
  totalUsers: number
  totalViews: number
}

export async function fetchAdminStats(): Promise<ApiStats> {
  const o = await request<{
    totalPosts: number; publishedPosts: number; draftPosts: number; scheduledPosts: number
    visibleComments: number; pendingComments: number; pendingLinks: number; mediaCount: number; userCount: number; totalViews: number
  }>('/api/admin/overview')
  return {
    totalPosts: o.totalPosts,
    publishedPosts: o.publishedPosts,
    draftPosts: o.draftPosts,
    scheduledPosts: o.scheduledPosts,
    totalComments: o.visibleComments,
    pendingComments: o.pendingComments,
    pendingLinks: o.pendingLinks,
    totalMedia: o.mediaCount,
    totalUsers: o.userCount,
    totalViews: o.totalViews,
  }
}
