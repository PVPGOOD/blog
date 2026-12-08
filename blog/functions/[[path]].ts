/**
 * Cloudflare Pages Function：前台的边缘层。
 *
 *   静态资源（带扩展名的路径）          → 直接返回
 *   /media/{sha256}.{ext}             → 内容仓库图片，反向代理到 /api/content/media，边缘缓存一年（按内容哈希寻址，永不变化）
 *   /sitemap.xml /sitemaps/* /robots.txt /rss.xml /indexnow-key.txt
 *                                     → 同主机反向代理到 API，去掉 API 主机的 X-Robots-Tag
 *   其它 HTML 路由                     → GET {API_ORIGIN}/api/seo/resolve
 *        document  → HTMLRewriter 改写 <head>，注入 <script id="seo-data">
 *        redirect  → 301
 *        notFound  → 404 + index.html（前端渲染 404 页）
 *        gone      → 410 + index.html
 *        API 不可用 → 原样返回 index.html（降级，不影响访问）
 *   非正式域名（*.pages.dev、预览部署）  → 301 到 CANONICAL_HOST（只保留 blog.pvpgood.com 一个入口）
 *   本地调试（localhost / 127.0.0.1）   → 不跳转，按预览处理（noindex）
 *
 * 环境变量（wrangler.toml 或 Pages 项目设置）：
 *   API_ORIGIN          后端地址，例如 https://v1.pvpgood.com
 *   CANONICAL_HOST      正式域名，例如 blog.pvpgood.com；其它主机（本地调试除外）一律 301 到这里
 *   SEO_PRERENDER_BODY  预留开关（默认关闭，见 docs/decisions.md D15）
 */

interface Env {
  API_ORIGIN: string
  CANONICAL_HOST?: string
  SEO_PRERENDER_BODY?: string
  ASSETS: { fetch(input: Request | URL | string): Promise<Response> }
}

interface PagesContext {
  request: Request
  env: Env
  next(): Promise<Response>
  waitUntil(promise: Promise<unknown>): void
}

declare const caches: {
  default: {
    match(request: Request): Promise<Response | undefined>
    put(request: Request, response: Response): Promise<void>
  }
}

interface SeoMetaTag { name?: string | null; property?: string | null; content: string }
interface SeoLinkTag { rel: string; href: string; type?: string | null; title?: string | null }
interface SeoDocument {
  kind: 'document' | 'redirect' | 'notFound' | 'gone'
  statusCode: number
  path: string
  location?: string | null
  title: string
  robots: string
  meta: SeoMetaTag[]
  links: SeoLinkTag[]
  jsonLd: object[]
}

declare const HTMLRewriter: {
  new (): {
    on(selector: string, handlers: { element(el: HtmlElement): void }): InstanceType<typeof HTMLRewriter>
    transform(response: Response): Response
  }
}
interface HtmlElement {
  setInnerContent(content: string, options?: { html: boolean }): void
  append(content: string, options?: { html: boolean }): void
  remove(): void
}

const PROXIED: Array<[RegExp, (m: RegExpMatchArray) => string]> = [
  [/^\/sitemap\.xml$/, () => '/api/seo/sitemap.xml'],
  [/^\/sitemaps\/([a-z]+)\.xml$/, (m) => `/api/seo/sitemaps/${m[1]}.xml`],
  [/^\/robots\.txt$/, () => '/api/seo/robots.txt'],
  [/^\/rss\.xml$/, () => '/api/feeds/rss.xml'],
  [/^\/indexnow-key\.txt$/, () => '/api/seo/indexnow-key.txt'],
]

const RESOLVE_TIMEOUT_MS = 3000

/** 内容仓库图片：文件名就是内容的 SHA-256，同一地址内容永远不变 */
const MEDIA_PATH = /^\/media\/([0-9a-f]{64}\.(?:png|jpg|gif|webp|avif|svg|bmp|ico))$/
const MEDIA_HEADERS = ['Content-Type', 'Cache-Control', 'ETag', 'Content-Security-Policy', 'X-Content-Type-Options']

export async function onRequest(context: PagesContext): Promise<Response> {
  const { request, env } = context
  const url = new URL(request.url)

  // 严格单域名：pvpgood.pages.dev 与各预览部署地址都跳到正式域名，避免重复内容与多入口
  if (env.CANONICAL_HOST && url.hostname !== env.CANONICAL_HOST && !isLocalHost(url.hostname)) {
    return Response.redirect(`https://${env.CANONICAL_HOST}${url.pathname}${url.search}`, 301)
  }
  const preview = env.CANONICAL_HOST ? url.hostname !== env.CANONICAL_HOST : url.hostname.endsWith('.pages.dev')

  const media = url.pathname.match(MEDIA_PATH)
  if (media) return serveMedia(context, media[1])

  for (const [pattern, target] of PROXIED) {
    const match = url.pathname.match(pattern)
    if (match) return proxy(env, target(match), preview, url.pathname === '/robots.txt', request)
  }

  const isAsset = /\.[a-z0-9]+$/i.test(url.pathname) && !url.pathname.endsWith('.html')
  if (isAsset && (request.method === 'GET' || request.method === 'HEAD')) {
    const asset = await context.next()
    // 不存在的静态文件会被 _redirects 的 SPA 回退成 index.html（200 + text/html），而 /assets/* 带一年的 immutable 缓存：
    // 部署切换瞬间请求到还没就位的资源时，浏览器 / CDN 会把 HTML 当 CSS/JS 永久缓存，整页样式丢失。这里改为不缓存的 404。
    if ((asset.headers.get('content-type') ?? '').includes('text/html')) {
      return new Response('Not Found', {
        status: 404,
        headers: { 'Content-Type': 'text/plain; charset=utf-8', 'Cache-Control': 'no-store', 'X-Robots-Tag': 'noindex' },
      })
    }
    return markPreview(asset, preview)
  }
  if (request.method !== 'GET' || url.pathname.startsWith('/api/')) {
    return markPreview(await context.next(), preview)
  }

  const shell = await env.ASSETS.fetch(new URL('/index.html', url))
  const doc = await resolve(env, url, request)
  if (!doc) return markPreview(shell, preview)

  if (doc.kind === 'redirect' && doc.location) {
    return Response.redirect(new URL(doc.location, url).toString(), 301)
  }

  const status = doc.kind === 'notFound' ? 404 : doc.kind === 'gone' ? 410 : 200
  // 友链页：把友链列表直接写进初始 HTML（与页面显示的内容一致，Vue 挂载后接管），不执行 JS 的爬虫也能跟随链接
  const friends = doc.kind === 'document' && url.pathname === '/links' ? await friendLinks(env, request) : null

  let rewriter = new HTMLRewriter()
    .on('title', { element: (el) => el.setInnerContent(escapeText(doc.title)) })
    .on('meta[name="description"]', { element: (el) => el.remove() })
    .on('head', { element: (el) => el.append(renderHead(doc, preview) + (friends ? renderFriendsJsonLd(friends, url) : ''), { html: true }) })
  if (friends) {
    rewriter = rewriter.on('#app', { element: (el) => el.setInnerContent(renderFriendsHtml(friends, doc.title), { html: true }) })
  }
  const rewritten = rewriter.transform(shell)

  const headers = new Headers(rewritten.headers)
  headers.set('Content-Type', 'text/html; charset=utf-8')
  headers.set('Cache-Control', 'public, max-age=0, must-revalidate')
  if (preview) headers.set('X-Robots-Tag', 'noindex, nofollow')
  return new Response(rewritten.body, { status, headers })
}

interface FriendLink { name: string; url: string; description?: string | null; rel?: string | null }

async function friendLinks(env: Env, request: Request): Promise<FriendLink[] | null> {
  const controller = new AbortController()
  const timer = setTimeout(() => controller.abort(), RESOLVE_TIMEOUT_MS)
  try {
    const response = await fetch(`${env.API_ORIGIN}/api/links`, { headers: clientHeaders(request, { Accept: 'application/json' }), signal: controller.signal })
    if (!response.ok) return null
    const data = (await response.json()) as { links?: FriendLink[] }
    return (data.links ?? []).filter((l) => /^https?:\/\//i.test(l.url))
  } catch {
    return null
  } finally {
    clearTimeout(timer)
  }
}

/** rel 规则与前台 friendLinkRel 一致：noopener（保留来源），非 follow 时追加 nofollow / sponsored / ugc */
function friendRel(rel?: string | null): string {
  return rel && ['nofollow', 'sponsored', 'ugc'].includes(rel) ? `noopener ${rel}` : 'noopener'
}

function renderFriendsHtml(links: FriendLink[], title: string): string {
  const heading = escapeText(title.split(' · ')[0] || '友链')
  const items = links
    .map((l) => `<li><a href="${escapeAttr(l.url)}" target="_blank" rel="${friendRel(l.rel)}">${escapeText(l.name)}</a>${l.description ? ` — ${escapeText(l.description)}` : ''}</li>`)
    .join('')
  return `<main class="prerender-links"><h1>${heading}</h1><ul>${items}</ul></main>`
}

function renderFriendsJsonLd(links: FriendLink[], url: URL): string {
  const data = {
    '@context': 'https://schema.org',
    '@type': 'CollectionPage',
    url: `${url.origin}/links`,
    mainEntity: {
      '@type': 'ItemList',
      numberOfItems: links.length,
      itemListElement: links.map((l, i) => ({ '@type': 'ListItem', position: i + 1, name: l.name, url: l.url })),
    },
  }
  return `<script type="application/ld+json">${safeJson(data)}</script>`
}

function isLocalHost(hostname: string): boolean {
  return hostname === 'localhost' || hostname === '127.0.0.1' || hostname === '[::1]'
}

/**
 * 转发给后端的访客原始 UA：后端据此识别 Googlebot、Bingbot 等并记录抓取情况（管理后台「爬虫抓取」）。
 * 只用于统计，不参与任何判断。
 */
function clientHeaders(request: Request, extra: Record<string, string> = {}): Record<string, string> {
  const ua = request.headers.get('user-agent')
  return ua ? { ...extra, 'X-Client-User-Agent': ua.slice(0, 512) } : extra
}

async function resolve(env: Env, url: URL, request: Request): Promise<SeoDocument | null> {
  const query = new URLSearchParams({ path: url.pathname })
  const q = url.searchParams.get('q')
  if (q) query.set('q', q)

  const controller = new AbortController()
  const timer = setTimeout(() => controller.abort(), RESOLVE_TIMEOUT_MS)
  try {
    const response = await fetch(`${env.API_ORIGIN}/api/seo/resolve?${query}`, {
      headers: clientHeaders(request, { Accept: 'application/json' }),
      signal: controller.signal,
    })
    return response.ok ? ((await response.json()) as SeoDocument) : null
  } catch {
    return null
  } finally {
    clearTimeout(timer)
  }
}

/**
 * 仓库图片：先查边缘缓存，未命中再回源 API 并写入缓存（只缓存 200）。
 * 保留后端的 immutable 缓存头与沙箱 CSP（SVG 直接打开也不执行脚本）。
 */
async function serveMedia(context: PagesContext, file: string): Promise<Response> {
  const { request, env } = context
  if (request.method !== 'GET' && request.method !== 'HEAD') return new Response('Method Not Allowed', { status: 405 })

  const cacheKey = new Request(new URL(`/media/${file}`, request.url).toString(), { method: 'GET' })
  const cached = await caches.default.match(cacheKey)
  if (cached) return cached

  try {
    const upstream = await fetch(`${env.API_ORIGIN}/api/content/media/${file}`)
    const headers = new Headers({ 'X-Robots-Tag': 'noindex' })
    for (const name of MEDIA_HEADERS) {
      const value = upstream.headers.get(name)
      if (value) headers.set(name, value)
    }
    if (!upstream.ok) {
      headers.set('Cache-Control', 'no-store')
      return new Response(upstream.status === 404 ? 'Not Found' : 'Unavailable', { status: upstream.status === 404 ? 404 : 502, headers })
    }
    const response = new Response(upstream.body, { status: 200, headers })
    context.waitUntil(caches.default.put(cacheKey, response.clone()))
    return response
  } catch {
    return new Response('Service unavailable', { status: 503, headers: { 'Cache-Control': 'no-store' } })
  }
}

async function proxy(env: Env, path: string, preview: boolean, isRobots: boolean, request: Request): Promise<Response> {
  if (preview && isRobots) {
    return new Response('User-agent: *\nDisallow: /\n', { headers: { 'Content-Type': 'text/plain; charset=utf-8' } })
  }
  try {
    const upstream = await fetch(`${env.API_ORIGIN}${path}`, { headers: clientHeaders(request) })
    const headers = new Headers()
    for (const name of ['Content-Type', 'Cache-Control', 'Last-Modified', 'ETag']) {
      const value = upstream.headers.get(name)
      if (value) headers.set(name, value)
    }
    if (preview) headers.set('X-Robots-Tag', 'noindex, nofollow')
    return new Response(upstream.body, { status: upstream.status, headers })
  } catch {
    return new Response('Service unavailable', { status: 503 })
  }
}

function renderHead(doc: SeoDocument, preview: boolean): string {
  const robots = preview ? 'noindex, nofollow' : doc.robots
  const parts: string[] = [`<meta name="robots" content="${escapeAttr(robots)}">`]

  for (const m of doc.meta) {
    if (m.name === 'robots') continue
    parts.push(m.property
      ? `<meta property="${escapeAttr(m.property)}" content="${escapeAttr(m.content)}">`
      : `<meta name="${escapeAttr(m.name ?? '')}" content="${escapeAttr(m.content)}">`)
  }
  for (const l of doc.links) {
    const extra = `${l.type ? ` type="${escapeAttr(l.type)}"` : ''}${l.title ? ` title="${escapeAttr(l.title)}"` : ''}`
    parts.push(`<link rel="${escapeAttr(l.rel)}" href="${escapeAttr(l.href)}"${extra}>`)
  }
  for (const obj of doc.jsonLd) {
    parts.push(`<script type="application/ld+json">${safeJson(obj)}</script>`)
  }
  // 前端 useSeo 首屏直接复用，避免再请求一次
  parts.push(`<script id="seo-data" type="application/json">${safeJson(doc)}</script>`)
  return parts.join('')
}

function markPreview(response: Response, preview: boolean): Response {
  if (!preview) return response
  const copy = new Response(response.body, response)
  copy.headers.set('X-Robots-Tag', 'noindex, nofollow')
  return copy
}

function escapeAttr(value: string): string {
  return value.replace(/&/g, '&amp;').replace(/"/g, '&quot;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
}

function escapeText(value: string): string {
  return value.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
}

/** JSON 放进 <script> 时转义 <、>、&，防止内容里的 </script> 截断标签 */
function safeJson(value: unknown): string {
  return JSON.stringify(value).replace(/</g, '\\u003c').replace(/>/g, '\\u003e').replace(/&/g, '\\u0026')
}
