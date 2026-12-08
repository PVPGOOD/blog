import { Marked } from 'marked'
import type { RendererObject, Tokens } from 'marked'
import hljs from 'highlight.js/lib/core'
import { escapeHtml, safeImageSrc, safeUrl, sanitizeHtml } from '../security'
import { createMarkdownExtensions, renderAlert } from './extensions'

// 注册常用语言（按需扩展）
import javascript from 'highlight.js/lib/languages/javascript'
import typescript from 'highlight.js/lib/languages/typescript'
import xml from 'highlight.js/lib/languages/xml'
import css from 'highlight.js/lib/languages/css'
import json from 'highlight.js/lib/languages/json'
import bash from 'highlight.js/lib/languages/bash'
import shell from 'highlight.js/lib/languages/shell'
import markdown from 'highlight.js/lib/languages/markdown'
import python from 'highlight.js/lib/languages/python'
import rust from 'highlight.js/lib/languages/rust'
import go from 'highlight.js/lib/languages/go'
import yaml from 'highlight.js/lib/languages/yaml'
import diff from 'highlight.js/lib/languages/diff'
import ini from 'highlight.js/lib/languages/ini'
import sql from 'highlight.js/lib/languages/sql'

hljs.registerLanguage('javascript', javascript)
hljs.registerLanguage('js', javascript)
hljs.registerLanguage('typescript', typescript)
hljs.registerLanguage('ts', typescript)
hljs.registerLanguage('html', xml)
hljs.registerLanguage('xml', xml)
hljs.registerLanguage('vue', xml)
hljs.registerLanguage('css', css)
hljs.registerLanguage('json', json)
hljs.registerLanguage('bash', bash)
hljs.registerLanguage('sh', bash)
hljs.registerLanguage('shell', shell)
hljs.registerLanguage('markdown', markdown)
hljs.registerLanguage('md', markdown)
hljs.registerLanguage('python', python)
hljs.registerLanguage('py', python)
hljs.registerLanguage('rust', rust)
hljs.registerLanguage('rs', rust)
hljs.registerLanguage('go', go)
hljs.registerLanguage('yaml', yaml)
hljs.registerLanguage('yml', yaml)
hljs.registerLanguage('diff', diff)
hljs.registerLanguage('ini', ini)
hljs.registerLanguage('toml', ini)
hljs.registerLanguage('sql', sql)


/* ============== 工具函数 ============== */

function slugify(text: string): string {
  return text
    .toLowerCase()
    .trim()
    .replace(/[\s\u3000]+/g, '-')
    .replace(/[^\w\u4e00-\u9fa5\-]/g, '')
    .replace(/-+/g, '-')
    .replace(/^-|-$/g, '')
}

function highlightCode(code: string, lang?: string): string {
  if (lang && hljs.getLanguage(lang)) {
    try {
      return hljs.highlight(code, { language: lang, ignoreIllegals: true }).value
    } catch {
      // ignore
    }
  }
  try {
    return hljs.highlightAuto(code).value
  } catch {
    return escapeHtml(code)
  }
}

/* ============== 渲染入口 ============== */

export interface RenderOptions {
  /**
   * 访客内容（评论预览）：与后端 RenderComment 保持一致——
   * 外链加 rel="nofollow ugc noopener"，图片不渲染、改成指向图片地址的链接。
   */
  userContent?: boolean
}

const USER_LINK_REL = 'nofollow ugc noopener'

export function renderMarkdown(md: string, options: RenderOptions = {}): string {
  const userContent = options.userContent === true
  const slugCache = new Map<string, number>()

  function uniqueSlug(base: string): string {
    const n = slugCache.get(base) ?? 0
    slugCache.set(base, n + 1)
    return n === 0 ? base : `${base}-${n}`
  }

  // 扩展语法（脚注、提示块、容器、定义列表、缩写、高亮/上下标/插入、段落属性），见 markdownExtensions.ts
  const extras = createMarkdownExtensions()

  const renderer: RendererObject = {
    code({ text, lang }: Tokens.Code) {
      // 支持 ```ts:src/main.ts 这样的语言:文件名头
      const rawLang = (lang || '').trim()
      const [language = 'text', ...rest] = rawLang.split(':')
      const filename = rest.join(':').trim()
      const highlighted = highlightCode(text, language)
      const dataCode = escapeHtml(text)
      return `<figure class="md-code" data-lang="${escapeHtml(language)}">
  <figcaption class="md-code-bar">
    <span class="md-code-lang">${escapeHtml(language)}</span>
    ${filename ? `<span class="md-code-file">${escapeHtml(filename)}</span>` : ''}
    <button type="button" class="md-code-copy" data-code="${dataCode}" aria-label="复制代码">Copy</button>
  </figcaption>
  <pre><code class="hljs language-${escapeHtml(language)}">${highlighted}</code></pre>
</figure>`
    },

    codespan({ text }: Tokens.Codespan) {
      return `<code class="md-inline-code">${text}</code>`
    },

    heading(this: { parser: { parseInline: (tokens: Tokens.Generic[]) => string } }, { tokens, depth }: Tokens.Heading) {
      const inner = this.parser.parseInline(tokens)
      const plain = tokens
        .map((t) => (t as { text?: string }).text ?? '')
        .join('')
      const id = uniqueSlug(slugify(plain))
      return `<h${depth} id="${id}" class="md-h md-h${depth}">
  <a class="md-anchor" href="#${id}" aria-label="锚点链接">#</a>
  <span>${inner}</span>
</h${depth}>`
    },

    image({ href, title, text }: Tokens.Image) {
      if (userContent) {
        const src = safeUrl(href)
        const external = /^(https?:)?\/\//i.test(src)
        return `<a class="md-link" href="${escapeHtml(src)}"${external ? ` target="_blank" rel="${USER_LINK_REL}"` : ''}>${escapeHtml(text || '图片')}</a>`
      }
      const alt = escapeHtml(text || '')
      const t = title ? escapeHtml(title) : alt
      const safeSrc = escapeHtml(safeImageSrc(href))
      return `<figure class="md-figure">
  <img src="${safeSrc}" alt="${alt}" data-lightbox="1" loading="lazy" decoding="async" />
  ${t ? `<figcaption class="md-caption">${t}</figcaption>` : ''}
</figure>`
    },

    link(this: { parser: { parseInline: (tokens: Tokens.Generic[]) => string } }, { href, title, tokens }: Tokens.Link) {
      const text = this.parser.parseInline(tokens)
      const safeHref = safeUrl(href)
      const isExternal = /^(https?:)?\/\//i.test(safeHref)
      const attrs = [
        `href="${escapeHtml(safeHref)}"`,
        title ? `title="${escapeHtml(title)}"` : '',
        isExternal ? `target="_blank" rel="${userContent ? USER_LINK_REL : 'noopener noreferrer'}"` : '',
      ]
        .filter(Boolean)
        .join(' ')
      return `<a class="md-link" ${attrs}>${text}</a>`
    },

    blockquote(this: { parser: { parse: (tokens: Tokens.Generic[]) => string } }, { tokens }: Tokens.Blockquote) {
      const inner = this.parser.parse(tokens)
      return renderAlert(inner) ?? `<blockquote class="md-quote">${inner}</blockquote>`
    },

    hr() {
      return `<hr class="md-hr" />`
    },
  }

  const instance = new Marked({
    gfm: true,
    breaks: false,
    renderer,
    /**
     * 安全：marked 默认会把 Markdown 中的 raw HTML（`<script>` `<iframe>` 等）
     * 原样保留。我们用 walkTokens 把 raw HTML token 改成纯文本类型，
     * 让它们以转义后的字符串显示而不是当作 DOM 注入。
     */
    walkTokens(token) {
      if (token.type === 'html') {
        const raw = (token as Tokens.HTML).text ?? ''
        ;(token as unknown as { type: string; text: string }).type = 'text'
        ;(token as unknown as { text: string }).text = escapeHtml(raw)
      }
    },
  })

  instance.use(extras.extension)

  // 表格在解析后包一层（GFM 表格默认 renderer 输出 <table>...</table>）
  let html = instance.parse(extras.preprocess(md)) as string
  html = extras.postprocess(html, (inline) => instance.parseInline(inline) as string)
  html = html.replace(
    /<table>([\s\S]*?)<\/table>/g,
    '<div class="md-table-wrap"><table>$1</table></div>'
  )
  // 纵深防御：再用 sanitizeHtml 把 walkTokens 漏掉的危险 tag / on* 属性扫一遍
  return sanitizeHtml(html)
}
