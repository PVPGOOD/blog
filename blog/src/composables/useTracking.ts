import { watch } from 'vue'
import { PAGE_VIEW_ENDPOINT } from '@/api/client'
import { observeBackendResponse } from '@/api/contract'
import { analyticsConsent, cookieVisitorId, randomVisitorId } from './useAnalyticsConsent'

const COOLDOWN_MS = 5_000
const recent = new Map<string, number>()
let memoryId: string | undefined
let fingerprint: Promise<string | undefined> | undefined
let consentVersion = 0

watch(analyticsConsent, () => {
  consentVersion++
  recent.clear()
  fingerprint = undefined
  memoryId = undefined
}, { flush: 'sync' })

async function browserId(): Promise<string> {
  const cookie = cookieVisitorId()
  if (cookie) return `c:${cookie}`

  if (analyticsConsent.value === 'cookie-or-fingerprint') {
    // 仅在 Cookie 不可用且明确同意指纹时加载；不向库的服务发送监测请求。
    fingerprint ??= import('@fingerprintjs/fingerprintjs')
      .then(({ default: FingerprintJS }) => FingerprintJS.load({ monitoring: false }))
      .then((agent) => agent.get())
      .then(({ visitorId }) => visitorId)
      .catch(() => undefined)
    const id = await fingerprint
    if (id) return `f:${id}`
  }

  memoryId ??= randomVisitorId()
  return `m:${memoryId}`
}

export async function track(path: string, title?: string) {
  if (analyticsConsent.value === 'off' || document.hidden) return
  if (/bot|spider|crawl|headless|lighthouse|phantom|puppeteer|selenium/i.test(navigator.userAgent)) return

  const now = Date.now()
  for (const [visited, at] of recent) {
    if (now - at >= COOLDOWN_MS) recent.delete(visited)
  }
  if (recent.has(path)) return
  recent.set(path, now)

  const version = consentVersion
  const search = new URLSearchParams(location.search)
  const payload = {
    path,
    title: title?.slice(0, 200),
    referrer: document.referrer ? new URL(document.referrer).origin : undefined,
    utmSource: search.get('utm_source')?.slice(0, 80),
    utmMedium: search.get('utm_medium')?.slice(0, 80),
    utmCampaign: search.get('utm_campaign')?.slice(0, 80),
  }

  try {
    const visitorId = await browserId()
    // 指纹读取期间收回同意时，丢弃尚未发出的上报。
    if (version !== consentVersion) return
    const response = await fetch(PAGE_VIEW_ENDPOINT, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ ...payload, visitorId, includeVisitDetails: true }),
      credentials: 'omit',
      keepalive: true,
    })
    observeBackendResponse(response)
  } catch { /* 统计失败不影响阅读 */ }
}
