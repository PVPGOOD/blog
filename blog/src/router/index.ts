import { createRouter, createWebHistory } from 'vue-router'
import { postPreviewPath } from '@blog/common'
import { site } from '@/site/profile'
import { track } from '@/composables/useTracking'
import { analyticsConsent } from '@/composables/useAnalyticsConsent'
import { watch } from 'vue'

const routes = [
  {
    path: '/',
    name: 'home',
    component: () => import('@/views/HomeView.vue'),
    meta: { title: '首页' },
  },
  {
    path: '/posts',
    name: 'posts',
    component: () => import('@/views/PostsView.vue'),
    meta: { title: '文章' },
  },
  {
    path: '/post/:slug',
    name: 'post',
    component: () => import('@/views/PostView.vue'),
  },
  {
    path: postPreviewPath,
    name: 'post-preview',
    component: () => import('@/views/PostPreviewView.vue'),
    meta: { title: '文章预览' },
  },
  {
    path: '/categories',
    name: 'categories',
    component: () => import('@/views/CategoriesView.vue'),
    meta: { title: '分类' },
  },
  {
    path: '/categories/:name',
    name: 'category',
    component: () => import('@/views/CategoriesView.vue'),
  },
  {
    path: '/tags',
    name: 'tags',
    component: () => import('@/views/TagsView.vue'),
    meta: { title: '标签' },
  },
  {
    path: '/tags/:name',
    name: 'tag',
    component: () => import('@/views/TagsView.vue'),
  },
  {
    path: '/archives',
    name: 'archives',
    component: () => import('@/views/ArchivesView.vue'),
    meta: { title: '归档' },
  },
  {
    path: '/about',
    name: 'about',
    component: () => import('@/views/AboutView.vue'),
    meta: { title: '关于' },
  },
  {
    path: '/guestbook',
    name: 'guestbook',
    component: () => import('@/views/GuestbookRoute.vue'),
  },
  {
    path: '/links',
    name: 'links',
    component: () => import('@/views/LinksView.vue'),
    meta: { title: '友链' },
  },
  {
    path: '/:pathMatch(.*)*',
    name: 'not-found',
    component: () => import('@/views/NotFoundView.vue'),
    meta: { title: '页面不存在', layout: 'plain' },
  },
]

const router = createRouter({
  history: createWebHistory(),
  routes,
  scrollBehavior(_, __, saved) {
    return saved || { top: 0 }
  },
})

function trackRoute(to: typeof router.currentRoute.value) {
  if (!to.name || to.name === 'not-found' || to.name === 'post-preview' || (to.name === 'guestbook' && !site.guestbookEnabled)) return
  // 等下一帧让 useSeo 写完 title 再发。
  setTimeout(() => {
    if (router.currentRoute.value === to) void track(to.path, document.title)
  }, 0)
}

router.afterEach((to, _from, failure) => {
  if (failure) return
  const base = site.title
  const t = (to.meta?.title as string | undefined) || (to.params.slug as string)
  document.title = t ? `${t} · ${base}` : base

  trackRoute(to)
})

watch(() => analyticsConsent.value !== 'off', (enabled) => {
  if (enabled) trackRoute(router.currentRoute.value)
})

export default router
