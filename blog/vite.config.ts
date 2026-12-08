import { defineConfig, transformWithEsbuild, type Plugin } from 'vite'
import vue from '@vitejs/plugin-vue'
import path from 'node:path'
import fs from 'node:fs/promises'
import { execSync } from 'node:child_process'

const API_TARGET = process.env.VITE_API_TARGET || 'http://127.0.0.1:5080'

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

/**
 * 构建时去掉 index.html 里的 HTML 注释：注释是写给开发者的说明，不需要发到线上。
 * 只在 build 生效，开发模式保留；条件注释（<!--[if ...]>）不动。
 */
function stripHtmlComments(): Plugin {
  return {
    name: 'strip-html-comments',
    apply: 'build',
    transformIndexHtml: {
      order: 'post',
      handler: (html) => html.replace(/[ \t]*<!--(?!\[if)[\s\S]*?-->[ \t]*\r?\n?/g, ''),
    },
  }
}

/**
 * 压缩 public/ 下的脚本（如 theme-init.js）。
 * 这些文件 Vite 只做复制，不压缩也不去注释，否则开发说明会随源码发到线上。
 * 它们必须保持固定地址：index.html 里以 `<script src="/theme-init.js">` 同步引用（防闪烁），CSP 也只允许同源脚本。
 */
function minifyPublicScripts(): Plugin {
  let outDir = 'dist'
  return {
    name: 'minify-public-scripts',
    apply: 'build',
    configResolved(config) {
      outDir = config.build.outDir
    },
    async closeBundle() {
      const dir = path.resolve(__dirname, outDir)
      for (const file of await fs.readdir(dir)) {
        if (!file.endsWith('.js')) continue
        const full = path.join(dir, file)
        const code = await fs.readFile(full, 'utf8')
        const { code: minified } = await transformWithEsbuild(code, full, { minify: true, legalComments: 'none' })
        await fs.writeFile(full, minified)
        console.log(`  ${file}  ${(code.length / 1024).toFixed(1)} kB → ${(minified.length / 1024).toFixed(1)} kB`)
      }
    },
  }
}

const ASSET_EPOCH = 'e2'

/**
 * 开发与本地预览共用的转发规则：
 * /api 直接转发到后端（避免跨域、mixed content、Cookie 丢失）；
 * 订阅源、SEO 文件与内容仓库图片按边缘函数的规则改写路径，保证本地与线上表现一致。
 */
const PROXY = {
  '/api': { target: API_TARGET, changeOrigin: true, ws: false },
  '/rss.xml': { target: API_TARGET, changeOrigin: true, rewrite: () => '/api/feeds/rss.xml' },
  '/sitemap.xml': { target: API_TARGET, changeOrigin: true, rewrite: () => '/api/seo/sitemap.xml' },
  '/sitemaps': { target: API_TARGET, changeOrigin: true, rewrite: (path: string) => `/api/seo${path}` },
  '/robots.txt': { target: API_TARGET, changeOrigin: true, rewrite: () => '/api/seo/robots.txt' },
  '/media': { target: API_TARGET, changeOrigin: true, rewrite: (path: string) => `/api/content${path}` },
}

export default defineConfig({
  plugins: [vue(), stripHtmlComments(), minifyPublicScripts()],
  define: {
    __APP_BUILD__: JSON.stringify(appBuild),
  },
  esbuild: {
    drop: ['debugger'],
    legalComments: 'none',
  },
  resolve: {
    alias: {
      '@': path.resolve(__dirname, 'src'),
    },
  },
  build: {
    // 现代浏览器（Cloudflare Pages + 自动更新的浏览器）：少一层降级转换与 polyfill
    target: 'es2022',
    modulePreload: { polyfill: false },
    // 压缩体积统计要 gzip 一遍全部产物，构建慢且用不上（Cloudflare 自己会压缩）
    reportCompressedSize: false,
    rollupOptions: {
      output: {
        // 手动分块：
        //   vendor   框架（vue、vue-router、unhead）：写文章、改样式都不会变，回访直接命中缓存
        //   markdown marked + highlight.js：只有文章页、关于页、留言板用得到，不进首屏
        // 不手动分时 Rollup 会把这些共用模块提到入口，首屏白白多下载约 90KB
        manualChunks(id) {
          if (/[\\/]node_modules[\\/](marked|highlight\.js)[\\/]/.test(id)) return 'markdown'
          if (/[\\/]node_modules[\\/](vue|vue-router|@vue|@unhead|unhead|hookable)[\\/]/.test(id)) return 'vendor'
          // security.ts 几乎每个页面都要用（safeUrl / safeImageSrc）。它被 markdown.ts 引用，
          // 不单独拆出来的话会被并进 markdown 分块，首页、友链页就会跟着下载整个 markdown 分块
          if (/[\\/]src[\\/]utils[\\/]security\./.test(id)) return 'shared'
          if (/[\\/]src[\\/]utils[\\/]markdown/.test(id)) return 'markdown'
          return undefined
        },
        // 资源文件名带代次后缀：曾经有资源地址被缓存成 HTML（见 functions/[[path]].ts 中的说明），
        // 需要让所有资源换一批新地址时把 ASSET_EPOCH 加一
        entryFileNames: `assets/[name]-[hash]-${ASSET_EPOCH}.js`,
        chunkFileNames: `assets/[name]-[hash]-${ASSET_EPOCH}.js`,
        assetFileNames: `assets/[name]-[hash]-${ASSET_EPOCH}[extname]`,
      },
    },
  },
  server: {
    port: 5173,
    open: true,
    proxy: PROXY,
  },
  preview: {
    port: 4173,
    proxy: PROXY,
  },
})
