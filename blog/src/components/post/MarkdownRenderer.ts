import { nextTick, onBeforeUnmount, watch, type Ref } from 'vue'
import { useLightbox } from '@/composables/useLightbox'

/**
 * MarkdownRenderer 的 DOM 增强逻辑：
 *   - 复制按钮
 *   - 图片 Lightbox + hover 浮动预览
 *   - 锚点平滑滚动
 *
 * 这些都依赖渲染后的 DOM，所以单独抽出来一个组合式函数。
 * 调用方传入 root ref 与 source getter，source 变化会自动重绑。
 */
export function useMarkdownBindings(
  root: Ref<HTMLElement | null>,
  source: () => string
) {
  const { open } = useLightbox()

  let cleanups: Array<() => void> = []

  function cleanup() {
    cleanups.forEach((fn) => fn())
    cleanups = []
  }

  /* ============== 复制按钮 ============== */
  function bindCopyButtons() {
    if (!root.value) return
    const buttons = root.value.querySelectorAll<HTMLButtonElement>('.md-code-copy')
    buttons.forEach((btn) => {
      const handler = async () => {
        const code = btn.dataset.code || ''
        try {
          await navigator.clipboard.writeText(code)
          const original = btn.textContent
          btn.textContent = 'Copied'
          btn.classList.add('is-copied')
          setTimeout(() => {
            btn.textContent = original
            btn.classList.remove('is-copied')
          }, 1500)
        } catch {
          btn.textContent = 'Failed'
          setTimeout(() => (btn.textContent = 'Copy'), 1500)
        }
      }
      btn.addEventListener('click', handler)
      cleanups.push(() => btn.removeEventListener('click', handler))
    })
  }

  /* ============== 图片 Lightbox + hover 预览 ============== */
  function bindImages() {
    if (!root.value) return
    const imgs = root.value.querySelectorAll<HTMLImageElement>('img[data-lightbox]')
    const items = Array.from(imgs).map((img) => ({
      src: img.getAttribute('src') || '',
      alt: img.getAttribute('alt') || '',
    }))
    imgs.forEach((img, idx) => {
      img.classList.add('md-img')
      const onClick = () => open(items, idx)
      const onEnter = () => showHoverPreview(img)
      const onLeave = () => hideHoverPreview()
      img.addEventListener('click', onClick)
      img.addEventListener('mouseenter', onEnter)
      img.addEventListener('mouseleave', onLeave)
      cleanups.push(() => {
        img.removeEventListener('click', onClick)
        img.removeEventListener('mouseenter', onEnter)
        img.removeEventListener('mouseleave', onLeave)
      })
    })
  }

  /* ============== 浮动 hover 预览 ============== */
  let previewEl: HTMLDivElement | null = null
  let previewHideTimer: number | null = null

  function ensurePreviewEl(): HTMLDivElement {
    if (previewEl) return previewEl
    const el = document.createElement('div')
    el.className = 'md-img-preview'
    el.setAttribute('aria-hidden', 'true')
    document.body.appendChild(el)
    previewEl = el
    return el
  }

  function showHoverPreview(img: HTMLImageElement) {
    if (previewHideTimer) {
      window.clearTimeout(previewHideTimer)
      previewHideTimer = null
    }
    const el = ensurePreviewEl()
    const src = img.getAttribute('src') || ''
    const alt = img.getAttribute('alt') || ''
    // 用 createElement + setAttribute 而非 innerHTML 字符串拼接，避免被
    // 解析后的 src/alt（已经是 HTML-decoded 文本）破坏属性边界形成 XSS。
    el.replaceChildren()
    const previewImg = document.createElement('img')
    previewImg.src = src
    previewImg.alt = alt
    el.appendChild(previewImg)

    // 计算位置：默认在图片右侧；右侧空间不足则放左侧；
    // 上下尽量对齐图片中线，但不出视口
    const rect = img.getBoundingClientRect()
    const vw = window.innerWidth
    const vh = window.innerHeight
    const gap = 12
    const maxW = Math.min(vw * 0.7, 960)
    const maxH = vh * 0.88

    el.style.maxWidth = `${maxW}px`
    el.style.maxHeight = `${maxH}px`

    // 等图片加载得到自然宽高，再二次定位
    requestAnimationFrame(() => {
      if (!previewEl) return
      const pw = previewEl.offsetWidth
      const ph = previewEl.offsetHeight

      // 横向：右优先
      let left = rect.right + gap
      if (left + pw > vw - 12) {
        left = rect.left - gap - pw
        if (left < 12) {
          // 视口太窄就居中显示在视口内
          left = Math.max(12, (vw - pw) / 2)
        }
      }

      // 纵向：让预览中线对齐图片中线
      const imgMid = rect.top + rect.height / 2
      let top = imgMid - ph / 2
      if (top < 12) top = 12
      if (top + ph > vh - 12) top = vh - 12 - ph

      previewEl.style.left = `${left}px`
      previewEl.style.top = `${top}px`
      previewEl.classList.add('is-visible')
    })
  }

  function hideHoverPreview() {
    if (!previewEl) return
    previewEl.classList.remove('is-visible')
    // 延迟销毁避免快速切换时闪烁
    previewHideTimer = window.setTimeout(() => {
      if (previewEl && !previewEl.classList.contains('is-visible')) {
        previewEl.remove()
        previewEl = null
      }
    }, 200)
  }

  /* ============== 锚点 ============== */
  function bindAnchors() {
    if (!root.value) return
    const anchors = root.value.querySelectorAll<HTMLAnchorElement>('.md-anchor')
    anchors.forEach((a) => {
      const handler = (e: MouseEvent) => {
        const id = a.getAttribute('href')?.slice(1)
        if (!id) return
        e.preventDefault()
        const el = document.getElementById(id)
        if (el) {
          el.scrollIntoView({ behavior: 'smooth', block: 'start' })
          history.replaceState(null, '', `#${id}`)
        }
      }
      a.addEventListener('click', handler)
      cleanups.push(() => a.removeEventListener('click', handler))
    })
  }

  watch(
    source,
    async () => {
      cleanup()
      await nextTick()
      bindCopyButtons()
      bindImages()
      bindAnchors()
    },
    { immediate: true, flush: 'post' }
  )

  onBeforeUnmount(() => {
    cleanup()
    if (previewHideTimer) {
      window.clearTimeout(previewHideTimer)
      previewHideTimer = null
    }
    if (previewEl) {
      previewEl.remove()
      previewEl = null
    }
  })
}
