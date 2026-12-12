import { onBeforeUnmount, onMounted, ref, watch } from 'vue'

interface Options {
  rootRef: { value: HTMLElement | null }
  source: { value: string }
}

/** 根据文章正文的位置计算阅读进度（0~1）。 */
export function useReadingProgress({ rootRef, source }: Options) {
  const progress = ref(0)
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

  watch(() => source.value, onScroll, { flush: 'post' })

  onMounted(() => {
    window.addEventListener('scroll', onScroll, { passive: true })
    window.addEventListener('resize', onScroll, { passive: true })
    onScroll()
  })

  onBeforeUnmount(() => {
    window.removeEventListener('scroll', onScroll)
    window.removeEventListener('resize', onScroll)
    if (raf) cancelAnimationFrame(raf)
  })

  return { progress }
}
