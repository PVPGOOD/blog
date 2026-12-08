/**
 * 前端 PageView 上报：保证只在"真实人 + 真实进入"时发包。
 *
 * 多重去重 / 防 spam 设计：
 *   1. 同一会话同一 path 在 30 分钟内只首次上报为"独立浏览"
 *      （这层判断在后端做；前端用 sessionStorage 短路本地重复请求即可）
 *   2. 同一 path 在 5 秒内不重复发（防 SPA 路由抖动 / Vue dev HMR）
 *   3. document.hidden（浏览器后台 tab 被预热）→ 不上报
 *   4. UA 包含 headless / lighthouse / bot 关键字 → 不上报（兜底）
 *   5. 404 页面在 router 处过滤；/admin 等路径后端也会忽略
 *
 * 失败一律静默；用 sendBeacon 优先 fetch keepalive 兜底。
 */

import { PAGE_VIEW_ENDPOINT } from '@/api/client'
import { observeBackendResponse } from '@/api/contract'

interface TrackPayload {
  path: string
  title?: string
  referrer?: string
  utmSource?: string
  utmMedium?: string
  utmCampaign?: string
}

const SS_KEY = 'track-window-v1'
const COOLDOWN_MS = 5_000
const WINDOW_MS = 30 * 60 * 1000

interface WindowCache {
  /** path -> 最近一次上报时间戳 */
  [path: string]: number
}

function loadCache(): WindowCache {
  try {
    const raw = sessionStorage.getItem(SS_KEY)
    if (!raw) return {}
    const parsed = JSON.parse(raw) as WindowCache
    // 清掉超过窗口的旧记录
    const now = Date.now()
    let dirty = false
    for (const k of Object.keys(parsed)) {
      if (now - parsed[k] > WINDOW_MS) {
        delete parsed[k]
        dirty = true
      }
    }
    if (dirty) sessionStorage.setItem(SS_KEY, JSON.stringify(parsed))
    return parsed
  } catch {
    return {}
  }
}

function saveCache(cache: WindowCache) {
  try { sessionStorage.setItem(SS_KEY, JSON.stringify(cache)) } catch {}
}

function looksLikeBot(): boolean {
  const ua = (navigator.userAgent || '').toLowerCase()
  return /bot|spider|crawl|headless|lighthouse|phantom|puppeteer|selenium/.test(ua)
}

let inflight = false

export function track(path: string, title?: string) {
  // 0. 浏览器后台预热 tab：document.hidden → 跳过；但保持记录避免之后 visible 时被算重复
  if (typeof document !== 'undefined' && document.hidden) return

  // 1. 兜底过滤明显的 bot UA（即使后端也会过滤）
  if (typeof navigator !== 'undefined' && looksLikeBot()) return

  // 2. 防短时间重复
  const now = Date.now()
  const cache = loadCache()
  const lastAt = cache[path]
  if (lastAt && now - lastAt < COOLDOWN_MS) return

  // 3. 防止并发触发同一帧多次提交
  if (inflight) return
  inflight = true

  cache[path] = now
  saveCache(cache)

  const payload: TrackPayload = {
    path,
    title,
    referrer: document.referrer || undefined,
  }
  try {
    const usp = new URLSearchParams(window.location.search)
    payload.utmSource = usp.get('utm_source') ?? undefined
    payload.utmMedium = usp.get('utm_medium') ?? undefined
    payload.utmCampaign = usp.get('utm_campaign') ?? undefined
  } catch { /* SSR / 异常环境 */ }

  // 优先 sendBeacon
  try {
    if ('sendBeacon' in navigator) {
      const blob = new Blob([JSON.stringify(payload)], { type: 'application/json' })
      const ok = navigator.sendBeacon(PAGE_VIEW_ENDPOINT, blob)
      if (ok) {
        inflight = false
        return
      }
    }
  } catch { /* 退回 fetch */ }

  fetch(PAGE_VIEW_ENDPOINT, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(payload),
    credentials: 'include',
    keepalive: true,
  })
    .then(observeBackendResponse)
    .catch(() => { /* ignore */ })
    .finally(() => { inflight = false })
}
