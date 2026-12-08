import { createApp } from 'vue'
import App from './App.vue'
import router from './router'
import '@/styles/fonts.css'
import '@blog/common/styles/base.css'
import '@blog/common/styles/hljs.css'
import '@blog/common/styles/markdown.css'
import '@/styles/charts.css'
import '@/styles/ui.css'
// 主题颜色变量在 JS 中注入 :root（导入即应用）。必须在启动时加载：登录页、初始化页不经过带主题切换按钮的后台布局
import '@/composables/useThemes'
import { registerUnauthorizedHandler } from '@/api/http'

registerUnauthorizedHandler((path) => {
  if (!path.startsWith('/api/admin/')) return
  const current = router.currentRoute.value.fullPath
  if (current.startsWith('/login')) return
  router.replace({ path: '/login', query: { redirect: current } })
})

const app = createApp(App)
app.use(router)
app.mount('#app')
