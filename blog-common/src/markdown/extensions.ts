import type { MarkedExtension, TokenizerAndRendererExtension, Tokens } from 'marked'
import { escapeHtml } from '../security'

/**
 * marked 的扩展语法（与后端 Markdig 的 UseAdvancedExtensions 尽量对齐），不引入额外依赖：
 *
 *   ==高亮==  ++插入++  ^上标^  ~下标~
 *   脚注        文中 [^id]，文末 [^id]: 内容（统一输出到正文末尾）
 *   提示块      > [!NOTE] / [!TIP] / [!IMPORTANT] / [!WARNING] / [!CAUTION]（在 blockquote 渲染时识别）
 *   自定义容器  ::: tip 可选标题 … :::
 *   定义列表    术语 换行 `:   定义`
 *   缩写        *[AOT]: Ahead-Of-Time compilation（正文中的 AOT 加悬停提示）
 *   段落属性    段落末尾 {.class #id}
 *
 * 每次渲染调用 createMarkdownExtensions() 得到独立的状态（脚注编号、缩写表）。
 */

type InlineThis = { lexer: { inlineTokens: (src: string) => Tokens.Generic[] } }
type BlockThis = { lexer: { blockTokens: (src: string) => Tokens.Generic[] } }
type ParserThis = { parser: { parseInline: (tokens: Tokens.Generic[]) => string; parse: (tokens: Tokens.Generic[]) => string } }

function wrapInline(name: string, marker: RegExp, tag: string, startChar: string): TokenizerAndRendererExtension {
  return {
    name,
    level: 'inline',
    start(src: string) {
      const i = src.indexOf(startChar)
      return i < 0 ? undefined : i
    },
    tokenizer(this: InlineThis, src: string) {
      const m = marker.exec(src)
      if (!m) return undefined
      return { type: name, raw: m[0], text: m[1], tokens: this.lexer.inlineTokens(m[1]!) }
    },
    renderer(this: ParserThis, token) {
      return `<${tag}>${this.parser.parseInline((token as Tokens.Generic).tokens ?? [])}</${tag}>`
    },
  }
}

const ALERTS: Record<string, string> = {
  NOTE: '说明',
  TIP: '提示',
  IMPORTANT: '重要',
  WARNING: '警告',
  CAUTION: '注意',
}

/** 渲染 blockquote 内部 HTML 后调用：首段以 [!TYPE] 开头时输出提示块，否则返回 null */
export function renderAlert(innerHtml: string): string | null {
  const m = /^\s*<p>\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\][ \t]*(?:<br\s*\/?>)?\s*/i.exec(innerHtml)
  if (!m) return null
  const type = m[1]!.toUpperCase()
  let body = innerHtml.slice(m[0].length)
  // 标记独占首段时会留下一个空段落
  body = body.replace(/^<\/p>\s*/, '')
  if (!body.startsWith('<')) body = `<p>${body}`
  return `<div class="md-alert md-alert-${type.toLowerCase()}" role="note">
  <p class="md-alert-title">${ALERTS[type]}</p>
  ${body}
</div>`
}

export function createMarkdownExtensions() {
  const footnoteOrder: string[] = []
  const footnoteDefs = new Map<string, string>()
  const abbreviations = new Map<string, string>()

  const footnoteRef: TokenizerAndRendererExtension = {
    name: 'footnoteRef',
    level: 'inline',
    start(src: string) {
      const i = src.indexOf('[^')
      return i < 0 ? undefined : i
    },
    tokenizer(src: string) {
      const m = /^\[\^([^\]\s]+)\](?!:)/.exec(src)
      if (!m) return undefined
      return { type: 'footnoteRef', raw: m[0], id: m[1] }
    },
    renderer(token) {
      const id = String((token as Tokens.Generic).id)
      if (!footnoteOrder.includes(id)) footnoteOrder.push(id)
      const n = footnoteOrder.indexOf(id) + 1
      const safe = escapeHtml(id)
      return `<sup class="md-fn-ref"><a href="#fn-${safe}" id="fnref-${safe}" aria-describedby="md-footnotes-label">${n}</a></sup>`
    },
  }

  const footnoteDef: TokenizerAndRendererExtension = {
    name: 'footnoteDef',
    level: 'block',
    start(src: string) {
      const m = /^\[\^[^\]\s]+\]:/m.exec(src)
      return m ? m.index : undefined
    },
    tokenizer(src: string) {
      const m = /^\[\^([^\]\s]+)\]:[ \t]+([^\n]*(?:\n(?: {2,}|\t)[^\n]*)*)(?:\n|$)/.exec(src)
      if (!m) return undefined
      footnoteDefs.set(m[1]!, m[2]!.replace(/\n(?: {2,}|\t)/g, ' ').trim())
      return { type: 'footnoteDef', raw: m[0] }
    },
    renderer() {
      return ''
    },
  }

  const container: TokenizerAndRendererExtension = {
    name: 'container',
    level: 'block',
    start(src: string) {
      const m = /^:::[ \t]*[\w-]+/m.exec(src)
      return m ? m.index : undefined
    },
    tokenizer(this: BlockThis, src: string) {
      const m = /^:::[ \t]*([\w-]+)(?:[ \t]+([^\n]*))?\n([\s\S]*?)\n:::[ \t]*(?:\n|$)/.exec(src)
      if (!m) return undefined
      return { type: 'container', raw: m[0], kind: m[1], title: m[2]?.trim() ?? '', tokens: this.lexer.blockTokens(m[3]!) }
    },
    renderer(this: ParserThis, token) {
      const t = token as Tokens.Generic
      const kind = String(t.kind).toLowerCase().replace(/[^\w-]/g, '')
      const title = t.title ? `<p class="md-container-title">${escapeHtml(String(t.title))}</p>` : ''
      return `<div class="md-container md-container-${kind}">${title}${this.parser.parse(t.tokens ?? [])}</div>`
    },
  }

  const definitionList: TokenizerAndRendererExtension = {
    name: 'definitionList',
    level: 'block',
    start(src: string) {
      const m = /^[^\n]+\n:[ \t]+/m.exec(src)
      return m ? m.index : undefined
    },
    tokenizer(this: InlineThis, src: string) {
      const m = /^([^\n:][^\n]*)\n((?::[ \t]+[^\n]*(?:\n|$)(?:(?: {2,}|\t)[^\n]*(?:\n|$))*)+)/.exec(src)
      if (!m) return undefined
      const defs = m[2]!
        .split(/\n(?=:[ \t]+)/)
        .map((d) => d.replace(/^:[ \t]+/, '').replace(/\n(?: {2,}|\t)/g, ' ').trim())
        .filter(Boolean)
      return {
        type: 'definitionList',
        raw: m[0],
        term: this.lexer.inlineTokens(m[1]!.trim()),
        defs: defs.map((d) => this.lexer.inlineTokens(d)),
      }
    },
    renderer(this: ParserThis, token) {
      const t = token as Tokens.Generic
      const dds = (t.defs as Tokens.Generic[][]).map((d) => `<dd>${this.parser.parseInline(d)}</dd>`).join('')
      return `<dl class="md-dl"><dt>${this.parser.parseInline(t.term as Tokens.Generic[])}</dt>${dds}</dl>`
    },
  }

  const extension: MarkedExtension = {
    extensions: [
      footnoteDef,
      container,
      definitionList,
      footnoteRef,
      wrapInline('mark', /^==(?=\S)([\s\S]*?\S)==/, 'mark', '=='),
      wrapInline('ins', /^\+\+(?=\S)([\s\S]*?\S)\+\+/, 'ins', '++'),
      wrapInline('sup', /^\^(?=\S)([^\s^]+)\^/, 'sup', '^'),
      // 单个 ~ 为下标；~~删除线~~ 仍交给 GFM
      wrapInline('sub', /^~(?!~)(?=\S)([^\s~]+)~(?!~)/, 'sub', '~'),
    ],
  }

  /** 解析前：取出缩写定义行 */
  function preprocess(md: string): string {
    return md.replace(/^\*\[([^\]\n]+)\]:[ \t]*([^\n]+)\n?/gm, (_all, abbr: string, title: string) => {
      abbreviations.set(abbr.trim(), title.trim())
      return ''
    })
  }

  /** 解析后：段落属性、缩写提示、文末脚注 */
  function postprocess(html: string, renderInline: (md: string) => string): string {
    let out = html.replace(/<p>([\s\S]*?)[ \t]*\{((?:[.#][\w-]+[ \t]*)+)\}<\/p>/g, (_all, body: string, attrs: string) => {
      const classes = [...attrs.matchAll(/\.([\w-]+)/g)].map((m) => m[1]).join(' ')
      const id = /#([\w-]+)/.exec(attrs)?.[1]
      return `<p${id ? ` id="${id}"` : ''}${classes ? ` class="${classes}"` : ''}>${body}</p>`
    })

    if (abbreviations.size) out = applyAbbreviations(out, abbreviations)

    const used = footnoteOrder.filter((id) => footnoteDefs.has(id))
    if (used.length) {
      const items = used
        .map((id) => {
          const safe = escapeHtml(id)
          return `<li id="fn-${safe}">${renderInline(footnoteDefs.get(id)!)} <a href="#fnref-${safe}" class="md-fn-back" aria-label="返回正文">↩</a></li>`
        })
        .join('')
      out += `<section class="md-footnotes" aria-labelledby="md-footnotes-label"><p id="md-footnotes-label" class="md-footnotes-title">脚注</p><ol>${items}</ol></section>`
    }
    return out
  }

  return { extension, preprocess, postprocess }
}

/** 只替换文本节点中的缩写，跳过标签内部以及 code / pre / a / abbr 里的内容 */
function applyAbbreviations(html: string, abbreviations: Map<string, string>): string {
  const names = [...abbreviations.keys()].sort((a, b) => b.length - a.length).map((a) => a.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'))
  const pattern = new RegExp(`(^|[^\\w])(${names.join('|')})(?=[^\\w]|$)`, 'g')
  const skip = new Set(['code', 'pre', 'a', 'abbr'])
  const stack: string[] = []

  return html
    .split(/(<[^>]+>)/)
    .map((part) => {
      if (part.startsWith('<')) {
        const m = /^<\s*(\/)?\s*([a-z0-9]+)/i.exec(part)
        if (m && skip.has(m[2]!.toLowerCase())) {
          if (m[1]) stack.pop()
          else if (!part.endsWith('/>')) stack.push(m[2]!.toLowerCase())
        }
        return part
      }
      if (stack.length || !part) return part
      return part.replace(pattern, (_all, before: string, abbr: string) =>
        `${before}<abbr title="${escapeHtml(abbreviations.get(abbr) ?? '')}">${abbr}</abbr>`)
    })
    .join('')
}
