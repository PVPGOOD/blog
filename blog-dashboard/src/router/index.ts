import { createRouter, createWebHistory } from 'vue-router'
import { isUsable, useReadiness } from '@/composables/useReadiness'
import { setPageTitle } from '@/composables/usePendingCounts'

const adminChildren = [
  { path: '', name: 'admin-overview', component: () => import('@/views/admin/AdminOverviewView.vue'), meta: { title: '概览' } },
  { path: 'posts', name: 'admin-posts', component: () => import('@/views/admin/AdminPostsView.vue'), meta: { title: '文章' } },
  { path: 'posts/:id/edit', name: 'admin-post-editor', component: () => import('@/views/admin/AdminPostEditorView.vue'), meta: { title: '编辑文章' } },
  { path: 'content', name: 'admin-content', component: () => import('@/views/admin/AdminContentView.vue'), meta: { title: '内容仓库' } },
  { path: 'categories', name: 'admin-categories', component: () => import('@/views/admin/AdminCategoriesView.vue'), meta: { title: '分类' } },
  { path: 'comments', name: 'admin-comments', component: () => import('@/views/admin/AdminCommentsView.vue'), meta: { title: '评论' } },
  { path: 'analytics', name: 'admin-analytics', component: () => import('@/views/admin/AdminAnalyticsView.vue'), meta: { title: '流量分析' } },
  { path: 'seo', name: 'admin-seo', component: () => import('@/views/admin/AdminSeoView.vue'), meta: { title: 'SEO' } },
  { path: 'links', name: 'admin-links', component: () => import('@/views/admin/AdminLinksView.vue'), meta: { title: '友链' } },
  { path: 'profile', name: 'admin-profile', component: () => import('@/views/admin/AdminProfileView.vue'), meta: { title: '首页与资料' } },
  { path: 'copy', name: 'admin-copy', component: () => import('@/views/admin/AdminCopyView.vue'), meta: { title: '页面文案' } },
  { path: 'about', name: 'admin-about', component: () => import('@/views/admin/AdminAboutView.vue'), meta: { title: '关于页' } },
  { path: 'tokens', name: 'admin-tokens', component: () => import('@/views/admin/AdminTokensView.vue'), meta: { title: 'Token' } },
  { path: 'audit', name: 'admin-audit', component: () => import('@/views/admin/AdminAuditView.vue'), meta: { title: '审计日志' } },
]

const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: '/', redirect: '/admin' },
    { path: '/setup', name: 'setup', component: () => import('@/views/SetupView.vue'), meta: { title: '初始化' } },
    { path: '/login', name: 'login', component: () => import('@/views/LoginView.vue'), meta: { title: '登录' } },
    { path: '/admin', component: () => import('@/views/admin/AdminLayout.vue'), children: adminChildren },
    { path: '/:pathMatch(.*)*', redirect: '/admin' },
  ],
})

// 进入任何页面前确认后端已就绪：数据库未初始化、没有管理员、网关密钥未生效时统一进入初始化页
router.beforeEach(async (to) => {
  if (to.name === 'setup') return true
  const result = await useReadiness().ensure()
  return isUsable(result) ? true : { name: 'setup', query: { redirect: to.fullPath } }
})

router.afterEach((to) => {
  setPageTitle(`${String(to.meta.title ?? '后台管理')} · Dashboard`)
})

export default router
