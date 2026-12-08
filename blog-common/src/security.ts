/**
 * 前端统一安全层：URL 协议白名单、HTML 清洗、外链 rel 修饰。
 *
 * 设计准则：
 *   - 与后端 `Infrastructure/SafeUrl.cs` 同策略，前后端任一被绕过都不应导致 XSS。
 *   - 所有用户输入直接进入 `<a :href>` / `<img :src>` 之前都必须过 `safeUrl` / `safeImageSrc`。
 *   - Markdown 渲染除了协议白名单，还要剥离 raw HTML（marked 默认不剥）。
 */

/** 转义 HTML 特殊字符。供 attribute 值与文本拼接使用。 */
export function escapeHtml(s: string): string {
  return s
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;')
}

/**
 * URL 安全过滤：仅放行 http(s) / mailto / tel / 站内相对路径 / 锚点。
 * `javascript:` `data:` `vbscript:` `file:` 等一律改成 `#`。
 */
export function safeUrl(href: string | null | undefined): string {
  if (!href) return '#'
  const trimmed = href.trim()
  if (!trimmed) return '#'
  // 浏览器解析 URL 时会丢弃制表符、换行和开头的控制字符，含这些字符的地址（如 java<TAB>script:）
  // 可能被当成 javascript: 执行，一律拒绝；以 /\ 或 \ 开头会被当成协议相对地址跳到外站。
  if (/[\u0000-\u001F\u007F]/.test(trimmed)) return '#'
  if (trimmed.startsWith('/\\') || trimmed.startsWith('\\')) return '#'

  if (
    trimmed.startsWith('/') ||
    trimmed.startsWith('#') ||
    trimmed.startsWith('?') ||
    trimmed.startsWith('./') ||
    trimmed.startsWith('../')
  ) {
    return trimmed
  }

  if (/^[a-z][a-z0-9+.-]*:/i.test(trimmed)) {
    if (/^(https?|mailto|tel):/i.test(trimmed)) return trimmed
    return '#'
  }

  // 不带协议的相对地址
  return trimmed
}

/**
 * 图片 src 过滤：在 link 基础上额外允许 `data:image/*` （base64 内联图）。
 * 拒绝 `data:text/html` 这类危险 data URL。
 */
export function safeImageSrc(src: string | null | undefined): string {
  if (!src) return ''
  const trimmed = src.trim()
  if (/^data:image\//i.test(trimmed)) return trimmed
  return safeUrl(trimmed)
}

/** 是否绝对 http/https URL。 */
export function isHttpUrl(s: string | null | undefined): boolean {
  if (!s) return false
  return /^https?:\/\//i.test(s.trim())
}

/**
 * 把 marked 输出的 HTML 再过一遍：
 *   - 移除所有 `<script>` `<style>` `<iframe>` `<object>` `<embed>` `<form>` `<svg>` 块
 *   - 移除所有 `on*=` 事件属性
 *   - 移除属性中的 `javascript:` / `vbscript:` / `data:text/html`
 *
 * 注：marked 已经走过 walkTokens 把 raw HTML token 变成纯文本，但留作纵深防御。
 * 这是一个保守的字符串级清洗，不替代 DOMPurify；如未来要支持富文本编辑器再换。
 */
export function sanitizeHtml(html: string): string {
  if (!html) return ''
  let out = html
  // 移除整段危险 tag（含内容）
  out = out.replace(
    /<\s*(script|style|iframe|object|embed|form|svg)[\s\S]*?(<\s*\/\s*\1\s*>|$)/gi,
    ''
  )
  // 移除自闭合危险 tag
  out = out.replace(/<\s*(script|style|iframe|object|embed|form|svg)\b[^>]*\/?\s*>/gi, '')
  // 移除事件属性 on*="..." / on*='...' / on*=naked
  out = out.replace(/\son[a-z]+\s*=\s*"[^"]*"/gi, '')
  out = out.replace(/\son[a-z]+\s*=\s*'[^']*'/gi, '')
  out = out.replace(/\son[a-z]+\s*=\s*[^\s>]+/gi, '')
  // 危险协议
  out = out.replace(/(href|src)\s*=\s*"\s*javascript:[^"]*"/gi, '$1="#"')
  out = out.replace(/(href|src)\s*=\s*'\s*javascript:[^']*'/gi, "$1='#'")
  out = out.replace(/(href|src)\s*=\s*"\s*vbscript:[^"]*"/gi, '$1="#"')
  out = out.replace(/(href|src)\s*=\s*'\s*vbscript:[^']*'/gi, "$1='#'")
  out = out.replace(/(href|src)\s*=\s*"\s*data:text\/html[^"]*"/gi, '$1="#"')
  out = out.replace(/(href|src)\s*=\s*'\s*data:text\/html[^']*'/gi, "$1='#'")
  return out
}

/**
 * 安全 decodeURIComponent：异常时返回原字符串。
 * 用于路由参数 / query 解码，避免畸形 `%E0` 这类输入抛 URIError 导致页面卡死。
 */
export function safeDecode(value: string): string {
  try {
    return decodeURIComponent(value)
  } catch {
    return value
  }
}

/**
 * 仅允许站内相对路径作为登录后的跳转目标，避免 open redirect。
 * - 必须以 `/` 开头
 * - 不能以 `//` 开头（协议相对 URL，浏览器视为外站）
 * - 不能含 `\\` （某些浏览器把 backslash 解释为路径分隔）
 */
export function safeLocalPath(raw: string | null | undefined, fallback: string): string {
  if (!raw) return fallback
  if (typeof raw !== 'string') return fallback
  if (!raw.startsWith('/')) return fallback
  if (raw.startsWith('//')) return fallback
  if (raw.includes('\\')) return fallback
  return raw
}
