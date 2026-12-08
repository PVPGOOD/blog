/// <reference types="vite/client" />

declare module '*.vue' {
  import type { DefineComponent } from 'vue'
  const component: DefineComponent<{}, {}, any>
  export default component
}

declare module '*.md?raw' {
  const content: string
  export default content
}

/** 构建信息，见 vite.config.ts */
declare const __APP_BUILD__: { commit: string | null; version: string | null; buildTime: string }
