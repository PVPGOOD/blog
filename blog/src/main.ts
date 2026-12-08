import { createApp } from 'vue'
import { createHead } from '@unhead/vue/client'
import App from './App.vue'
import router from './router'
import '@/styles/fonts.css'
import '@blog/common/styles/base.css'
import '@blog/common/styles/hljs.css'
import '@blog/common/styles/markdown.css'
import { loadPosts } from '@/posts/data'
import { loadSite, site } from '@/site/profile'

// 启动时尝试拉取文章列表，失败不阻塞挂载（PostsView 会显示错误）
loadPosts().catch(() => { /* 错误已写入 postsState.error */ })

// 站点资料（标语、页面文案…）：有本地缓存时直接挂载并在后台刷新；
// 首次访问没有缓存时稍等接口，避免先闪出默认文案；接口慢或不可用时按默认值继续
const siteReady = loadSite().catch(() => { /* 使用缓存或 defaults.ts */ })
const timeout = new Promise((resolve) => setTimeout(resolve, 1500))

void (site.hasData ? Promise.resolve() : Promise.race([siteReady, timeout])).then(() => {
  const app = createApp(App)
  app.use(router)
  app.use(createHead())
  app.mount('#app')
})
