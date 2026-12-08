import { describe, expect, it } from 'vitest'
import { escapeHtml, isHttpUrl, safeDecode, safeImageSrc, safeLocalPath, safeUrl, sanitizeHtml } from '../src'

describe('safeUrl', () => {
  it.each([
    'https://example.com/a?b=1',
    'http://example.com',
    'mailto:me@example.com',
    'tel:+8612345678',
    '/post/hello',
    '#section',
    '?page=2',
    './a.png',
    '../b.png',
    'relative/path',
  ])('放行 %s', (url) => expect(safeUrl(url)).toBe(url))

  it.each([
    'javascript:alert(1)',
    'JaVaScRiPt:alert(1)',
    '  javascript:alert(1)',
    'vbscript:msgbox(1)',
    'data:text/html,<script>alert(1)</script>',
    'file:///etc/passwd',
    'java\tscript:alert(1)',
    'java\nscript:alert(1)',
    '\u0001javascript:alert(1)',
    '/\u005cevil.example',
    '\u005c\u005cevil.example',
    '',
    '   ',
    null,
    undefined,
  ])('拒绝 %j', (url) => expect(safeUrl(url)).toBe('#'))
})

describe('safeImageSrc', () => {
  it('允许 data:image 内联图', () => expect(safeImageSrc('data:image/png;base64,AAAA')).toBe('data:image/png;base64,AAAA'))
  it('拒绝其他 data: 地址', () => expect(safeImageSrc('data:text/html,x')).toBe('#'))
  it('空值返回空串（不渲染图片）', () => expect(safeImageSrc(null)).toBe(''))
})

describe('sanitizeHtml', () => {
  it.each([
    ['<p>a</p><script>alert(1)</script>', '<p>a</p>'],
    ['<iframe src="x"></iframe>b', 'b'],
    ['<svg><circle/></svg>c', 'c'],
    ['<img src="a.png" onerror="alert(1)">', '<img src="a.png">'],
    ["<a href='x' onclick='f()'>t</a>", "<a href='x'>t</a>"],
    ['<a href="javascript:alert(1)">t</a>', '<a href="#">t</a>'],
    ['<a href="data:text/html,x">t</a>', '<a href="#">t</a>'],
  ])('%s', (input, expected) => expect(sanitizeHtml(input)).toBe(expected))
})

describe('其他工具', () => {
  it('escapeHtml 转义五个特殊字符', () => expect(escapeHtml(`<a href="x">'&'</a>`)).toBe('&lt;a href=&quot;x&quot;&gt;&#39;&amp;&#39;&lt;/a&gt;'))
  it('isHttpUrl 只认绝对 http(s)', () => {
    expect(isHttpUrl(' https://a.example ')).toBe(true)
    expect(isHttpUrl('//a.example')).toBe(false)
    expect(isHttpUrl('ftp://a.example')).toBe(false)
  })
  it('safeDecode 遇到畸形编码返回原文', () => {
    expect(safeDecode('%E4%BD%A0')).toBe('你')
    expect(safeDecode('%E0')).toBe('%E0')
  })
  it.each([
    ['/admin/posts', '/admin/posts'],
    ['//evil.example', '/'],
    ['/\u005cevil.example', '/'],
    ['https://evil.example', '/'],
    [null, '/'],
  ])('safeLocalPath(%j) 防止开放重定向', (raw, expected) => expect(safeLocalPath(raw, '/')).toBe(expected))
})
