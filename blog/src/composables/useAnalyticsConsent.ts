import { ref } from 'vue'

// 新增 IP 与 UA 明细，之前的选择不能视为对此项的同意。
const PREFERENCE_KEY = 'blog-analytics-consent-v2'
const VISITOR_COOKIE = 'blog_analytics'
const COOKIE_LIFETIME = 30 * 24 * 60 * 60

type Choice = 'off' | 'cookie' | 'cookie-or-fingerprint'

function readChoice(value: string | null): Choice {
  return value === 'cookie' || value === 'cookie-or-fingerprint' ? value : 'off'
}

function storedChoice(): Choice {
  try { return readChoice(localStorage.getItem(PREFERENCE_KEY)) } catch { return 'off' }
}

export const analyticsConsent = ref(storedChoice())

function writeVisitorCookie(value: string, maxAge: number) {
  const secure = location.protocol === 'https:' ? '; Secure' : ''
  try { document.cookie = `${VISITOR_COOKIE}=${value}; Max-Age=${maxAge}; Path=/; SameSite=Lax${secure}` } catch {}
}

if (analyticsConsent.value === 'off' && readVisitorCookie()) writeVisitorCookie('', 0)

export function setAnalyticsConsent(choice: Choice) {
  if (choice === 'off') writeVisitorCookie('', 0)
  analyticsConsent.value = choice
  try { localStorage.setItem(PREFERENCE_KEY, choice) } catch {}
}

window.addEventListener('storage', (event) => {
  if (event.storageArea === localStorage && (event.key === PREFERENCE_KEY || event.key === null)) {
    const choice = readChoice(event.newValue)
    if (choice === 'off') writeVisitorCookie('', 0)
    analyticsConsent.value = choice
  }
})

function readVisitorCookie(): string | undefined {
  try { return document.cookie.match(/(?:^|;\s*)blog_analytics=([a-f0-9]{32})(?:;|$)/)?.[1] } catch {}
}

export function randomVisitorId(): string {
  const bytes = crypto.getRandomValues(new Uint8Array(16))
  return Array.from(bytes, (byte) => byte.toString(16).padStart(2, '0')).join('')
}

export function cookieVisitorId(): string | undefined {
  const existing = readVisitorCookie()
  if (existing) return existing
  writeVisitorCookie(randomVisitorId(), COOKIE_LIFETIME)
  return readVisitorCookie()
}
