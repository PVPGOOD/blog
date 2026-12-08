/** 接口地址前缀：默认同源（开发时由 Vite 代理、部署时由 Caddy 反代）；VITE_API_BASE 可指定其他地址 */
export const API_BASE = (import.meta.env.VITE_API_BASE ?? '').replace(/\/$/, '')
