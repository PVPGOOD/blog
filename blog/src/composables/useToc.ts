import { onBeforeUnmount, onMounted, ref, watch } from 'vue'

export interface TocItem {
  id: string
  text: string
  depth: number // 2, 3 or 4
}

interface Options {
  /** 文章正文容器 ref */
  rootRef: { value: HTMLElement | null }
  /** 当文章 source 变化时重新提取 */
  source: { value: string }
  /** 距视口顶部多少 px 算"当前章节"，默认 110 */
  offset?: number
}

export function useToc({ rootRef, source, offset = 110 }: Options) {
  const items = ref<TocItem[]>([])
  const activeId = ref<string>('')
  /** 用户是否开始阅读（root 顶部已经滚出视口顶部 80px 后） */
  const reading = ref(false)

  let rafId: number | null = null
  let resizeObserver: ResizeObserver | null = null
  let mutationObserver: MutationObserver | null = null
  let observedRoot: HTMLElement | null = null

  function queryHeadings(): HTMLElement[] {
    const root = rootRef.value
    if (!root) return []
    return Array.from(root.querySelectorAll<HTMLElement>('.md-h2, .md-h3, .md-h4'))
  }

  function extract() {
    const headings = queryHeadings()
    items.value = headings.map((h) => ({
      id: h.id,
      text: (h.querySelector('span')?.textContent || h.textContent || '').trim(),
      depth: h.classList.contains('md-h4') ? 4 : h.classList.contains('md-h3') ? 3 : 2,
    }))
    if (items.value.length && !activeId.value) {
      activeId.value = items.value[0].id
    }
    update()
  }

  function update() {
    const root = rootRef.value
    if (!root) return

    const rootTop = root.getBoundingClientRect().top
    reading.value = rootTop < 80

    const headings = queryHeadings()
    if (!headings.length) return

    let active = headings[0].id
    for (const h of headings) {
      const top = h.getBoundingClientRect().top
      if (top - offset <= 0) {
        active = h.id
      } else {
        break
      }
    }

    const rect = root.getBoundingClientRect()
    if (rect.bottom - window.innerHeight < 50) {
      active = headings[headings.length - 1].id
    }

    if (active && active !== activeId.value) {
      activeId.value = active
    }
  }

  function onScroll() {
    if (rafId != null) return
    rafId = requestAnimationFrame(() => {
      rafId = null
      update()
    })
  }

  function scrollTo(id: string) {
    const el = document.getElementById(id)
    if (!el) return
    el.tabIndex = -1
    el.focus({ preventScroll: true })
    const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches
    el.scrollIntoView({ behavior: reducedMotion ? 'instant' : 'smooth', block: 'start' })
    history.replaceState(null, '', `#${id}`)
    activeId.value = id
  }

  /** 在 root 元素就位 / 切换时重新挂载 ResizeObserver / MutationObserver */
  function attachToRoot() {
    const root = rootRef.value
    if (root === observedRoot) return

    if (resizeObserver) resizeObserver.disconnect()
    if (mutationObserver) mutationObserver.disconnect()
    resizeObserver = null
    mutationObserver = null
    observedRoot = root

    if (!root) return

    resizeObserver = new ResizeObserver(() => onScroll())
    resizeObserver.observe(root)

    mutationObserver = new MutationObserver(() => {
      // DOM 变化时（比如 markdown 异步插入完成）重新提取
      extract()
    })
    mutationObserver.observe(root, { childList: true, subtree: true })

    extract()
  }

  // root 就位时挂载
  watch(
    () => rootRef.value,
    () => attachToRoot(),
    { flush: 'post' }
  )

  // source 变化时重新提取
  watch(
    () => source.value,
    () => {
      requestAnimationFrame(() => {
        requestAnimationFrame(extract)
      })
    },
    { flush: 'post' }
  )

  onMounted(() => {
    window.addEventListener('scroll', onScroll, { passive: true })
    window.addEventListener('resize', onScroll, { passive: true })
    // 首次挂载（如果 ref 已就位）
    requestAnimationFrame(() => {
      attachToRoot()
      extract()
    })
  })

  onBeforeUnmount(() => {
    window.removeEventListener('scroll', onScroll)
    window.removeEventListener('resize', onScroll)
    if (resizeObserver) resizeObserver.disconnect()
    if (mutationObserver) mutationObserver.disconnect()
    if (rafId != null) cancelAnimationFrame(rafId)
  })

  return { items, activeId, reading, scrollTo }
}
