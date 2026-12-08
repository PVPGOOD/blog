import { computed, ref, type Ref } from 'vue'
import { avatarHue, avatarLetter } from '@blog/common'
import { useCommentVotes, type Floor, type Reply } from '@/composables/useComments'
import type { Vote } from '@/composables/commentModel'

export interface CommentFloorProps {
  floor: Floor
  /** 当前文章 slug，用于投票 */
  slug: string
  /** 用于回复表单回填用户信息 */
  defaultAuthor?: string
  defaultEmail?: string
  defaultWebsite?: string
  /** 已登录用户 */
  currentUser?: { username: string; email: string; avatarUrl?: string | null; role?: string } | null
  /** 提交中 */
  submitting?: boolean
}

export interface ReplyPayload {
  author: string
  email: string
  website?: string
  content: string
  parentId?: string
}

export type FloorEmit =
  | { type: 'reply'; floorId: number; payload: ReplyPayload }
  | { type: 'remove'; floorId: number }
  | { type: 'removeReply'; floorId: number; replyId: string }

interface FloatingTip {
  visible: boolean
  /** 视口坐标 */
  x: number
  y: number
  author: string
  /** 已渲染的 HTML */
  html: string
  /** 是否已删除 */
  tombstone: boolean
  /** 头像背景色 hue 用的种子 */
  avatarSeed: string
  avatarLetter: string
  /** 是否站长 */
  isAuthor: boolean
}

/**
 * CommentFloor 全部行为：投票、回复表单展开、引用气泡的 hover 浮层、
 * 跳转闪烁高亮、删除确认。
 */
export function useCommentFloor(
  props: CommentFloorProps,
  emit: (e: FloorEmit) => void
) {
  const { voteFloor, voteReply } = useCommentVotes(props.slug)

  function fmtCount(n?: number): string {
    const v = n ?? 0
    if (v <= 0) return ''
    if (v >= 1000) return (v / 1000).toFixed(1) + 'K'
    return String(v)
  }

  function onFloorVote(v: Vote) { void voteFloor(props.floor.id, v) }
  function onReplyVote(replyId: string, v: Vote) { void voteReply(replyId, v) }

  /** 当前展开的回复表单：null = 折叠；'floor' = 回复楼主；reply.id = 回复某条回复 */
  const replyTarget = ref<string | null>(null)

  /** 楼中楼回复列表的展开状态：参考 Discourse 默认展开 */
  const repliesOpen = ref(true)

  function openReply(target: string) {
    replyTarget.value = replyTarget.value === target ? null : target
  }
  function closeReply() {
    replyTarget.value = null
  }

  /** 找回复对应的目标人，便于显示 @xxx */
  function findReplyAuthor(parentId?: string | null): string {
    if (!parentId) return props.floor.author
    const r = props.floor.replies.find((x) => x.id === parentId)
    return r?.author || props.floor.author
  }

  /** 找父级回复的内容片段（用于"引用气泡"，取前 ~50 字符并尽量按句号断句） */
  function findReplySnippet(parentId?: string | null): string {
    if (!parentId) {
      return excerpt(props.floor.content, 50)
    }
    const r = props.floor.replies.find((x) => x.id === parentId)
    if (!r) return ''
    return excerpt(r.content, 50)
  }

  function excerpt(md: string, max: number): string {
    if (!md) return ''
    // 去掉 md 噪声：代码块、图片、链接括号、加粗 / 斜体符号、引用 / 标题前缀
    const plain = md
      .replace(/```[\s\S]*?```/g, ' ')
      .replace(/`[^`]*`/g, ' ')
      .replace(/!\[[^\]]*\]\([^)]*\)/g, ' ')
      .replace(/\[([^\]]*)\]\([^)]*\)/g, '$1')
      .replace(/[#>*_~]/g, '')
      .replace(/\s+/g, ' ')
      .trim()
    if (plain.length <= max) return plain
    // 在 max 之前找最近的句号 / 问号 / 感叹号断句
    const head = plain.slice(0, max)
    const breakAt = Math.max(
      head.lastIndexOf('。'),
      head.lastIndexOf('！'),
      head.lastIndexOf('？'),
      head.lastIndexOf('. '),
      head.lastIndexOf('! '),
      head.lastIndexOf('? '),
      head.lastIndexOf('，'),
      head.lastIndexOf(', ')
    )
    if (breakAt >= max * 0.5) {
      return plain.slice(0, breakAt + 1).trim() + '…'
    }
    return head.trim() + '…'
  }

  /** 是否为已删除的占位（后端把作者改成 [已删除]） */
  function isTombstone(r: Reply): boolean {
    return r.author === '[已删除]'
  }

  /* ============== 悬浮预览：hover 引用卡时显示父级完整内容 ============== */

  const tip = ref<FloatingTip>({
    visible: false,
    x: 0,
    y: 0,
    author: '',
    html: '',
    tombstone: false,
    avatarSeed: '',
    avatarLetter: '',
    isAuthor: false,
  })
  const tipEl = ref<HTMLElement | null>(null)
  /** 当前触发 tip 的引用卡 rect 与目标 rect，挂载后二次纠正用 */
  let lastAnchorRect: DOMRect | null = null
  let lastTargetRect: DOMRect | null = null

  /** 找父级评论（楼主或某条 reply） */
  function findParent(parentId?: string | null): {
    author: string
    html: string
    tombstone: boolean
    avatarSeed: string
    avatarLetter: string
    isAuthor: boolean
  } | null {
    if (!parentId) {
      return {
        author: props.floor.author,
        html: props.floor.contentHtml,
        tombstone: isFloorTombstone.value,
        avatarSeed: props.floor.author + props.floor.serverId,
        avatarLetter: avatarLetter(props.floor.author),
        isAuthor: props.floor.isAuthor,
      }
    }
    const r = props.floor.replies.find((x) => x.id === parentId)
    if (!r) return null
    return {
      author: r.author,
      html: r.contentHtml,
      tombstone: isTombstone(r),
      avatarSeed: r.author + r.id,
      avatarLetter: avatarLetter(r.author),
      isAuthor: r.isAuthor,
    }
  }

  let tipHideTimer: number | null = null
  let tipShowTimer: number | null = null
  let lastTipKey = ''

  function showTip(parentId: string | null | undefined, ev: MouseEvent) {
    const p = findParent(parentId)
    if (!p) return

    // 取消任何隐藏计划
    if (tipHideTimer) {
      clearTimeout(tipHideTimer)
      tipHideTimer = null
    }

    const el = ev.currentTarget as HTMLElement
    const anchorRect = el.getBoundingClientRect()
    lastAnchorRect = anchorRect

    let targetEl: HTMLElement | null = null
    if (parentId) {
      targetEl = document.getElementById(`cmt-${parentId}`)
        ?? document.getElementById(`cmt-floor-${parentId}`)
    }
    lastTargetRect = targetEl?.getBoundingClientRect() ?? null

    const key = `${parentId ?? ''}::${p.author}::${p.html.length}`
    // 同一目标且已显示，不重新计算（防抖：避免 mouseover 在 anchor 内冒泡导致重复）
    if (lastTipKey === key && tip.value.visible) return

    // 取消旧的延迟显示
    if (tipShowTimer) {
      clearTimeout(tipShowTimer)
      tipShowTimer = null
    }
    tipShowTimer = window.setTimeout(() => {
      tipShowTimer = null
      lastTipKey = key
      const pos = computeTipPos(anchorRect, lastTargetRect, 480, 320)
      tip.value = {
        visible: true,
        x: pos.x,
        y: pos.y,
        author: p.author,
        html: p.html,
        tombstone: p.tombstone,
        avatarSeed: p.avatarSeed,
        avatarLetter: p.avatarLetter,
        isAuthor: p.isAuthor,
      }
      // 一帧后用真实尺寸再修正
      requestAnimationFrame(() => {
        const node = tipEl.value
        if (!node) return
        const realW = node.offsetWidth
        const realH = node.offsetHeight
        const pos2 = computeTipPos(anchorRect, lastTargetRect, realW, realH)
        if (Math.abs(pos2.x - tip.value.x) > 1 || Math.abs(pos2.y - tip.value.y) > 1) {
          tip.value.x = pos2.x
          tip.value.y = pos2.y
        }
      })
    }, 80)
  }

  function hideTip() {
    if (tipShowTimer) {
      clearTimeout(tipShowTimer)
      tipShowTimer = null
    }
    if (tipHideTimer) clearTimeout(tipHideTimer)
    tipHideTimer = window.setTimeout(() => {
      tip.value.visible = false
      lastTipKey = ''
    }, 160)
  }

  function keepTip() {
    if (tipHideTimer) {
      clearTimeout(tipHideTimer)
      tipHideTimer = null
    }
  }

  /**
   * 计算 tooltip 位置，候选优先级：右 → 左 → 上 → 下 → 兜底夹紧。
   * 任一候选只要不与目标 rect 重叠 + 不出视口，就采用。
   */
  function computeTipPos(
    anchor: DOMRect,
    target: DOMRect | null,
    tipW: number,
    tipH: number
  ): { x: number; y: number } {
    const margin = 8
    const gap = 12
    const vpW = window.innerWidth
    const vpH = window.innerHeight

    function fits(x: number, y: number): boolean {
      if (x < margin || y < margin) return false
      if (x + tipW > vpW - margin) return false
      if (y + tipH > vpH - margin) return false
      if (!target) return true
      // 避开被引用源（多留 6px 间隙）
      const overlap =
        x < target.right + 6 && x + tipW > target.left - 6 &&
        y < target.bottom + 6 && y + tipH > target.top - 6
      return !overlap
    }

    const candidates: Array<{ x: number; y: number }> = [
      // 右侧（与引用卡顶部对齐）
      { x: anchor.right + gap, y: anchor.top },
      // 右侧 + 中线对齐
      { x: anchor.right + gap, y: Math.max(margin, anchor.top + anchor.height / 2 - tipH / 2) },
      // 左侧
      { x: anchor.left - tipW - gap, y: anchor.top },
      // 左侧 + 中线对齐
      { x: anchor.left - tipW - gap, y: Math.max(margin, anchor.top + anchor.height / 2 - tipH / 2) },
      // 上方
      { x: anchor.left, y: anchor.top - tipH - gap },
      { x: anchor.left, y: anchor.top - tipH - gap + 0 }, // 与上同
      // 下方
      { x: anchor.left, y: anchor.bottom + gap },
    ]

    const chosen = candidates.find((c) => fits(c.x, c.y))
    if (chosen) return chosen

    // 兜底：放在引用卡下方并夹到视口内
    let x = anchor.left
    let y = anchor.bottom + gap
    if (x + tipW > vpW - margin) x = vpW - tipW - margin
    if (x < margin) x = margin
    if (y + tipH > vpH - margin) y = Math.max(margin, vpH - tipH - margin)
    return { x, y }
  }

  /** 点击引用卡：滚动到目标评论 + 闪烁高亮，避免被 sticky header 挡 */
  function jumpToReply(parentId: string | null | undefined, ev: MouseEvent) {
    ev.preventDefault()
    hideTip()
    if (!parentId) return
    // 楼主在卡片自身 id="cmt-floor-{serverId}"；reply 是 id="cmt-{id}"
    // 先尝试 reply id；若不在当前楼层，回落到楼主
    let target = document.getElementById(`cmt-${parentId}`)
    if (!target && parentId === props.floor.serverId) {
      target = document.getElementById(`cmt-floor-${props.floor.serverId}`)
    }
    if (!target) {
      // 兜底：原样跳转
      window.location.hash = `#cmt-${parentId}`
      return
    }
    // 算出 sticky header 高度（默认 88px）
    const headerOffset = 88
    const rect = target.getBoundingClientRect()
    const top = rect.top + window.scrollY - headerOffset
    window.scrollTo({ top, behavior: 'smooth' })

    // 闪烁动画：移除旧 class 让 transition 重置
    target.classList.remove('flash')
    // force reflow
    void (target as HTMLElement).offsetWidth
    target.classList.add('flash')
    // CSS 动画 1.4s，留 200ms buffer 后清除 class
    setTimeout(() => target?.classList.remove('flash'), 1600)
  }

  const prefillForReply = computed(() => {
    if (!replyTarget.value || replyTarget.value === 'floor') return ''
    const r = props.floor.replies.find((x) => x.id === replyTarget.value)
    return r ? `@${r.author} ` : ''
  })

  function onSubmit(payload: {
    author: string
    email: string
    website?: string
    content: string
  }) {
    if (!replyTarget.value) return
    // 回复楼主 → parentId 留空，让后端默认挂在楼层根
    // 回复某条 reply → parentId = reply.id（server GUID）
    const parentId = replyTarget.value === 'floor' ? undefined : replyTarget.value
    emit({ type: 'reply', floorId: props.floor.id, payload: { ...payload, parentId } })
    closeReply()
  }

  function avatarStyle(seed: string) {
    const hue = avatarHue(seed)
    return {
      background: `hsl(${hue}, 65%, 55%)`,
    }
  }

  function repliesByOrder(): Reply[] {
    return [...props.floor.replies].sort(
      (a, b) => +new Date(a.createdAt) - +new Date(b.createdAt)
    )
  }

  /* ============== 删除：现在完全由后端 canDelete 决定 ============== */
  const canDeleteFloor = computed(() => props.floor.canDelete)
  const isFloorTombstone = computed(() => props.floor.author === '[已删除]')

  function deleteFloor() {
    if (!canDeleteFloor.value) return
    if (!confirm(`确认删除 #${props.floor.id} 楼？该楼下的所有回复也会一并删除。`)) return
    emit({ type: 'remove', floorId: props.floor.id })
  }

  function deleteReply(reply: Reply) {
    if (!reply.canDelete) return
    if (!confirm('确认删除这条回复？')) return
    emit({ type: 'removeReply', floorId: props.floor.id, replyId: reply.id })
  }

  // 抑制"声明但未使用"告警（只是为了将来扩展时保留 anchor rect）
  void lastAnchorRect

  return {
    onFloorVote, onReplyVote,
    fmtCount,
    replyTarget, repliesOpen, openReply, closeReply,
    findReplyAuthor, findReplySnippet,
    isTombstone,
    tip, tipEl: tipEl as Ref<HTMLElement | null>,
    showTip, hideTip, keepTip,
    jumpToReply,
    prefillForReply, onSubmit,
    avatarStyle, avatarLetter,
    repliesByOrder,
    canDeleteFloor, isFloorTombstone,
    deleteFloor, deleteReply,
  }
}

export { relativeTime } from '@blog/common'
