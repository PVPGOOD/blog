import { describe, expect, it } from 'vitest'
import { renderMarkdown } from '../src'

describe('renderMarkdown：安全', () => {
  it('原始 HTML 以文本显示，不会变成标签', () => {
    const html = renderMarkdown('<script>alert(1)</script>\n\n<img src=x onerror=alert(1)>')
    expect(html).not.toMatch(/<script|<img src=x/i)
    expect(html).toContain('&lt;script&gt;')
  })

  it('危险协议的链接和图片被替换', () => {
    const html = renderMarkdown('[点我](javascript:alert(1)) ![](javascript:alert(1))')
    expect(html).not.toContain('javascript:')
    expect(html).toContain('href="#"')
  })

  it('外链加 target 与 rel；站内链接不加', () => {
    const html = renderMarkdown('[外](https://a.example) [内](/post/b)')
    expect(html).toContain('href="https://a.example" target="_blank" rel="noopener noreferrer"')
    expect(html).toMatch(/href="\/post\/b">内/)
  })
})

describe('renderMarkdown：访客内容（userContent）', () => {
  it('外链加 nofollow ugc，图片改成链接', () => {
    const html = renderMarkdown('[外](https://a.example) ![猫](https://a.example/cat.png)', { userContent: true })
    expect(html).toContain('rel="nofollow ugc noopener"')
    expect(html).not.toContain('<img')
    expect(html).toContain('>猫</a>')
  })
})

describe('renderMarkdown：结构', () => {
  it('标题生成锚点，重名时加序号', () => {
    const html = renderMarkdown('## 安装\n\n## 安装')
    expect(html).toContain('id="安装"')
    expect(html).toContain('id="安装-1"')
  })

  it('代码块高亮，并支持「语言:文件名」', () => {
    const html = renderMarkdown('```ts:src/main.ts\nconst a = 1\n```')
    expect(html).toContain('class="hljs language-ts"')
    expect(html).toContain('<span class="md-code-file">src/main.ts</span>')
    expect(html).toContain('hljs-keyword')
  })

  it('表格包一层滚动容器', () => {
    expect(renderMarkdown('| a | b |\n| - | - |\n| 1 | 2 |')).toContain('<div class="md-table-wrap"><table>')
  })

  it('扩展语法：提示块与脚注', () => {
    expect(renderMarkdown('> [!TIP]\n> 小提示')).toContain('class="md-alert md-alert-tip"')
    const fn = renderMarkdown('正文[^1]\n\n[^1]: 脚注内容')
    expect(fn).toContain('class="md-fn-ref"')
    expect(fn).toContain('脚注内容')
  })
})
