import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'

interface Options {
  rootRef: { value: HTMLElement | null }
  /** 当 source 变化时重新统计字数 */
  source?: { value: string }
}

/**
 * 监听文章阅读进度（0~1）+ 字数（按整篇）+ 已读字数（按进度估算）
 */
export function useReadingProgress({ rootRef, source }: Options) {
  const progress = ref(0)
  const totalWords = ref(0)
  let raf: number | null = null

  function update() {
    const root = rootRef.value
    if (!root) return
    const rect = root.getBoundingClientRect()
    const viewport = window.innerHeight
    const total = rect.height - viewport
    if (total <= 0) {
      progress.value = rect.bottom <= viewport ? 1 : 0
      return
    }
    const passed = -rect.top
    progress.value = Math.max(0, Math.min(1, passed / total))
  }

  const onScroll = () => {
    if (raf) return
    raf = requestAnimationFrame(() => {
      raf = null
      update()
    })
  }

  function measure() {
    if (source) {
      totalWords.value = countWords(source.value)
      return
    }
    const root = rootRef.value
    if (!root) return
    totalWords.value = countWords(root.textContent || '')
  }

  if (source) {
    watch(
      () => source.value,
      () => {
        requestAnimationFrame(() => {
          measure()
          update()
        })
      },
      { immediate: true }
    )
  }

  onMounted(() => {
    window.addEventListener('scroll', onScroll, { passive: true })
    window.addEventListener('resize', onScroll, { passive: true })
    requestAnimationFrame(() => {
      measure()
      update()
    })
  })

  onBeforeUnmount(() => {
    window.removeEventListener('scroll', onScroll)
    window.removeEventListener('resize', onScroll)
    if (raf) cancelAnimationFrame(raf)
  })

  const readWords = computed(() =>
    Math.round(totalWords.value * progress.value)
  )

  return { progress, totalWords, readWords, refresh: update }
}

/**
 * 统计字数：中文按字符数，英文按词数
 * 返回近似的"阅读单位数"，用于进度面板展示
 */
export function countWords(text: string): number {
  if (!text) return 0
  // 移除代码块/行内代码（避免代码符号被算成大量字数）
  const stripped = text
    .replace(/```[\s\S]*?```/g, ' ')
    .replace(/`[^`]+`/g, ' ')
  const cn = (stripped.match(/[\u4e00-\u9fa5]/g) || []).length
  const en = stripped
    .replace(/[\u4e00-\u9fa5]/g, ' ')
    .split(/\s+/)
    .filter(Boolean).length
  return cn + en
}
