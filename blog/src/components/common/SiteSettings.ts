import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { useFonts, type FontFamilyKey } from '@/composables/useFonts'
import { useReaderSettings } from '@/composables/useReaderSettings'
import { theme, toggleTheme } from '@/composables/useThemes'

const RANGE_KEY = 'display-range-settings-v1'
const RANGE_DEFAULTS = {
  siteSize: 16,
  siteWeight: 400,
  articleSize: 17,
  articleWeight: 400,
  readerWidth: 820,
}

function normalizeWeight(value: unknown): number {
  return clamp(Math.round((Number(value) || 400) / 100) * 100, 400, 700)
}

function clamp(value: number, min: number, max: number): number {
  return Math.min(max, Math.max(min, value))
}

function loadRanges() {
  if (typeof localStorage === 'undefined') return { ...RANGE_DEFAULTS }
  try {
    const saved = JSON.parse(localStorage.getItem(RANGE_KEY) || '{}')
    return {
      siteSize: clamp(Number(saved.siteSize) || RANGE_DEFAULTS.siteSize, 14, 20),
      siteWeight: normalizeWeight(saved.siteWeight),
      articleSize: clamp(Number(saved.articleSize) || RANGE_DEFAULTS.articleSize, 15, 24),
      articleWeight: normalizeWeight(saved.articleWeight),
      readerWidth: clamp(Number(saved.readerWidth) || RANGE_DEFAULTS.readerWidth, 620, 1000),
    }
  } catch {
    return { ...RANGE_DEFAULTS }
  }
}

/**
 * SiteSettings 抽屉的所有逻辑：开关、Esc/滚动锁、字体/字号/阅读样式 setter。
 * 组件只做模板与样式的胶水。
 */
export function useSiteSettings() {
  const fonts = useFonts()
  const { settings, options, reset } = useReaderSettings()
  const route = useRoute()

  const open = ref(false)
  function show() { open.value = true }
  function hide() { open.value = false }

  function onKey(e: KeyboardEvent) {
    if (e.key === 'Escape' && open.value) hide()
  }

  watch(open, (v) => {
    if (v) {
      document.addEventListener('keydown', onKey)
      document.body.style.overflow = 'hidden'
    } else {
      document.removeEventListener('keydown', onKey)
      document.body.style.overflow = ''
    }
  })

  onBeforeUnmount(() => {
    document.removeEventListener('keydown', onKey)
    document.body.style.overflow = ''
  })

  /** 当前是否在文章页（决定是否高亮 reader 区段） */
  const inReader = computed(() => route.path.startsWith('/post/'))

  const savedRanges = loadRanges()
  const siteSizePx = ref(savedRanges.siteSize)
  const siteWeight = ref(savedRanges.siteWeight)
  const articleSizePx = ref(savedRanges.articleSize)
  const articleWeight = ref(savedRanges.articleWeight)
  const readerWidthPx = ref(savedRanges.readerWidth)

  function applyRanges() {
    const root = document.documentElement
    root.style.setProperty('--site-size', `${siteSizePx.value}px`)
    root.style.setProperty('--site-weight', String(siteWeight.value))
    root.style.setProperty('--reader-size', `${articleSizePx.value}px`)
    root.style.setProperty('--reader-weight', String(articleWeight.value))
    root.style.setProperty('--reader-width', `${readerWidthPx.value}px`)
  }

  watch([siteSizePx, siteWeight, articleSizePx, articleWeight, readerWidthPx], () => {
    applyRanges()
    try {
      localStorage.setItem(RANGE_KEY, JSON.stringify({
        siteSize: siteSizePx.value,
        siteWeight: siteWeight.value,
        articleSize: articleSizePx.value,
        articleWeight: articleWeight.value,
        readerWidth: readerWidthPx.value,
      }))
    } catch {}
  }, { immediate: true })

  function rangeStyle(value: number, min: number, max: number): Record<string, string> {
    return { '--range-value': `${((value - min) / (max - min)) * 100}%` }
  }

  function setSiteFamily(k: FontFamilyKey) { fonts.setSite(k) }
  function setReaderFamily(k: FontFamilyKey) { fonts.setReader(k) }

  function resetAll() {
    fonts.reset()
    reset()
    siteSizePx.value = RANGE_DEFAULTS.siteSize
    siteWeight.value = RANGE_DEFAULTS.siteWeight
    articleSizePx.value = RANGE_DEFAULTS.articleSize
    articleWeight.value = RANGE_DEFAULTS.articleWeight
    readerWidthPx.value = RANGE_DEFAULTS.readerWidth
    applyRanges()
  }

  return {
    open, show, hide,
    fonts, settings, options,
    inReader,
    siteSizePx, siteWeight, articleSizePx, articleWeight, readerWidthPx, rangeStyle,
    theme, toggleTheme,
    setSiteFamily, setReaderFamily,
    resetAll,
  }
}
