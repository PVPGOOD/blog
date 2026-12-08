import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'

// 库模式：只输出 ES 模块；vue、marked、highlight.js 由使用方提供（peerDependencies），不打进包里，避免页面里出现两份 Vue
export default defineConfig({
  plugins: [vue()],
  build: {
    lib: {
      entry: { index: 'src/index.ts', components: 'src/components/index.ts' },
      formats: ['es'],
    },
    rollupOptions: {
      external: ['vue', 'marked', /^highlight\.js(\/|$)/],
    },
    minify: false,
    sourcemap: true,
  },
})
