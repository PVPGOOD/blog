import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'
import path from 'node:path'
import { execSync } from 'node:child_process'

const apiTarget = process.env.VITE_API_TARGET || 'http://127.0.0.1:5080'
// 开发期模拟内网 Caddy：给 /api 请求注入网关密钥（默认值与后端 compose.yaml 的本地开发默认值一致）
const gatewayKey = process.env.ADMIN_GATEWAY_KEY || 'local-dev-admin-gateway-key-0123456789'

// 构建信息：CI（Woodpecker）里取 CI_COMMIT_SHA / CI_COMMIT_TAG，本地取 git HEAD
function gitHead(): string | null {
  try {
    return execSync('git rev-parse HEAD', { stdio: ['ignore', 'pipe', 'ignore'] }).toString().trim() || null
  } catch {
    return null
  }
}
const appBuild = {
  commit: process.env.CI_COMMIT_SHA || gitHead(),
  version: process.env.CI_COMMIT_TAG?.replace(/^v/, '') || null,
  buildTime: new Date().toISOString(),
}

export default defineConfig({
  plugins: [vue()],
  define: {
    __APP_BUILD__: JSON.stringify(appBuild),
  },
  resolve: {
    alias: {
      '@': path.resolve(__dirname, 'src'),
    },
  },
  server: {
    port: 5174,
    proxy: {
      '/api': {
        target: apiTarget,
        changeOrigin: true,
        headers: { 'X-Admin-Gateway': gatewayKey },
      },
      // 内容仓库图片（文章预览里的 /media/... 地址）；带网关头才能预览草稿里的图片
      '/media': { target: apiTarget, changeOrigin: true, rewrite: (path) => `/api/content${path}`, headers: { 'X-Admin-Gateway': gatewayKey } },
    },
  },
})
