import { computed, reactive, ref, watch, nextTick, type Ref } from 'vue'
import { renderMarkdown } from '@blog/common'

export interface IdentityUser {
  username: string
  email: string
  avatarUrl?: string | null
  role?: string
}

export interface CommentFormProps {
  variant?: 'floor' | 'reply'
  placeholder?: string
  submitLabel?: string
  showCancel?: boolean
  autofocus?: boolean
  initialAuthor?: string
  initialEmail?: string
  initialWebsite?: string
  prefill?: string
  /** 登录用户。给了就隐藏匿名身份字段，提交时不传 author/email/website */
  currentUser?: IdentityUser | null
  /** 提交中状态：禁用按钮 */
  submitting?: boolean
}

export interface SubmitPayload {
  author: string
  email: string
  website?: string
  content: string
}

export type ToolBtn = {
  key: string
  label: string
  icon: 'h' | 'b' | 'i' | 'quote' | 'code' | 'link' | 'list-ul' | 'list-ol'
  title: string
  action: () => void | Promise<void>
}

/**
 * CommentForm 行为：身份字段、Markdown 工具栏、Write/Preview 切换、键盘快捷键。
 *
 * UI 模板放在 .vue，样式放在 .css，逻辑全在这里。
 */
export function useCommentForm(
  props: Required<Omit<CommentFormProps, 'currentUser'>> & Pick<CommentFormProps, 'currentUser'>,
  emit: (evt: 'submit' | 'cancel', payload?: SubmitPayload) => void
) {
  const form = reactive({
    author: props.initialAuthor,
    email: props.initialEmail,
    website: props.initialWebsite,
    content: props.prefill,
  })

  watch(
    () => props.prefill,
    (v) => {
      if (v && !form.content) form.content = v
    }
  )

  /** 登录态变化时把表单里的匿名身份字段清空（防止登出后残留） */
  watch(
    () => props.currentUser,
    (u) => {
      if (u) {
        form.author = u.username
        form.email = u.email
      }
    },
    { immediate: true }
  )

  const isLoggedIn = computed(() => !!props.currentUser)

  const errors = ref<Partial<Record<'author' | 'email' | 'content', string>>>({})

  function validate(): boolean {
    errors.value = {}
    if (!isLoggedIn.value) {
      if (!form.author.trim()) errors.value.author = '昵称不能为空'
      // 邮箱选填，但若填了必须合法
      if (form.email && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(form.email))
        errors.value.email = '邮箱格式不正确'
    }
    if (!form.content.trim()) errors.value.content = '内容不能为空'
    return Object.keys(errors.value).length === 0
  }

  function onSubmit() {
    if (props.submitting) return
    if (!validate()) return

    if (isLoggedIn.value) {
      // 登录用户：author/email/website 由后端从 session 读，前端不需要传
      emit('submit', {
        author: '',
        email: '',
        website: undefined,
        content: form.content.trim(),
      })
    } else {
      emit('submit', {
        author: form.author.trim(),
        email: form.email.trim(),
        website: form.website.trim() || undefined,
        content: form.content.trim(),
      })
    }
    form.content = ''
    errors.value = {}
    tab.value = 'write'
  }

  /* ============== Write / Preview Tabs ============== */
  type Tab = 'write' | 'preview'
  const tab = ref<Tab>('write')
  const previewHtml = computed(() =>
    form.content.trim() ? renderMarkdown(form.content, { userContent: true }) : ''
  )

  /* ============== 文本区与工具栏 ============== */
  const textarea = ref<HTMLTextAreaElement | null>(null)

  interface Selection { start: number; end: number; value: string }
  function getSel(): Selection | null {
    const el = textarea.value
    if (!el) return null
    return { start: el.selectionStart, end: el.selectionEnd, value: el.value }
  }

  async function applyAround(prefix: string, suffix: string = prefix, hint = 'text') {
    const sel = getSel()
    if (!sel) return
    const { start, end, value } = sel
    const selected = value.slice(start, end) || hint
    const next = value.slice(0, start) + prefix + selected + suffix + value.slice(end)
    form.content = next
    await nextTick()
    const el = textarea.value
    if (el) {
      const cursorStart = start + prefix.length
      el.focus()
      el.setSelectionRange(cursorStart, cursorStart + selected.length)
    }
  }

  async function applyLinePrefix(prefix: string) {
    const sel = getSel()
    if (!sel) return
    const { start, end, value } = sel
    // 把选区扩展到行首/行尾
    const lineStart = value.lastIndexOf('\n', start - 1) + 1
    const lineEnd = (() => {
      const i = value.indexOf('\n', end)
      return i === -1 ? value.length : i
    })()
    const block = value.slice(lineStart, lineEnd)
    const transformed = block
      .split('\n')
      .map((l) => (l.trim() ? prefix + l : prefix.trim()))
      .join('\n')
    const next = value.slice(0, lineStart) + transformed + value.slice(lineEnd)
    form.content = next
    await nextTick()
    const el = textarea.value
    if (el) {
      el.focus()
      el.setSelectionRange(lineStart, lineStart + transformed.length)
    }
  }

  async function insertCodeBlock() {
    const sel = getSel()
    if (!sel) return
    const { start, end, value } = sel
    const selected = value.slice(start, end) || 'code'
    const block = `\n\`\`\`\n${selected}\n\`\`\`\n`
    const next = value.slice(0, start) + block + value.slice(end)
    form.content = next
    await nextTick()
    const el = textarea.value
    if (el) {
      const cursorStart = start + 5 // 跳到 ``` 后面那行
      el.focus()
      el.setSelectionRange(cursorStart, cursorStart + selected.length)
    }
  }

  async function insertLink() {
    const sel = getSel()
    if (!sel) return
    const { start, end, value } = sel
    const selected = value.slice(start, end) || 'text'
    const block = `[${selected}](url)`
    const next = value.slice(0, start) + block + value.slice(end)
    form.content = next
    await nextTick()
    const el = textarea.value
    if (el) {
      const urlStart = start + 1 + selected.length + 2
      el.focus()
      el.setSelectionRange(urlStart, urlStart + 3)
    }
  }

  const tools: ToolBtn[] = [
    { key: 'h', label: 'H', icon: 'h', title: '标题', action: () => applyLinePrefix('### ') },
    { key: 'b', label: 'B', icon: 'b', title: '加粗 (Cmd/Ctrl+B)', action: () => applyAround('**', '**', '加粗') },
    { key: 'i', label: 'I', icon: 'i', title: '斜体 (Cmd/Ctrl+I)', action: () => applyAround('*', '*', '斜体') },
    { key: 'quote', label: '”', icon: 'quote', title: '引用', action: () => applyLinePrefix('> ') },
    { key: 'code', label: '<>', icon: 'code', title: '代码块', action: insertCodeBlock },
    { key: 'link', label: '🔗', icon: 'link', title: '链接 (Cmd/Ctrl+K)', action: insertLink },
    { key: 'list-ul', label: '•', icon: 'list-ul', title: '无序列表', action: () => applyLinePrefix('- ') },
    { key: 'list-ol', label: '1.', icon: 'list-ol', title: '有序列表', action: () => applyLinePrefix('1. ') },
  ]

  function onKeydown(e: KeyboardEvent) {
    const cmd = e.metaKey || e.ctrlKey
    if (!cmd) return
    if (e.key === 'b' || e.key === 'B') {
      e.preventDefault()
      applyAround('**', '**', '加粗')
    } else if (e.key === 'i' || e.key === 'I') {
      e.preventDefault()
      applyAround('*', '*', '斜体')
    } else if (e.key === 'k' || e.key === 'K') {
      e.preventDefault()
      insertLink()
    } else if (e.key === 'Enter') {
      e.preventDefault()
      onSubmit()
    }
  }

  return {
    form,
    errors,
    isLoggedIn,
    tab,
    previewHtml,
    textarea: textarea as Ref<HTMLTextAreaElement | null>,
    tools,
    onSubmit,
    onKeydown,
  }
}
