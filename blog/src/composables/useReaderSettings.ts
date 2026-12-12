import { computed, reactive, watch } from 'vue'
import {
  useFonts,
  type FontFamilyKey,
  type FontSizeKey,
} from './useFonts'

/* ============================================================
 * 阅读偏好（仅文章页）
 *   - width   ← 正文宽度
 *   - tocMode ← 目录显示模式
 *   - fontFamily / fontSize ← 转发给 useFonts.reader scope
 * ============================================================ */

export type TocMode = 'smart' | 'top' | 'hidden'
export type WidthMode = 'narrow' | 'normal' | 'wide'
/**
 * 文章阅读样式：
 *   - centered  ← 默认。居中阅读列，标题与正文左对齐，段落不缩进
 *   - indented  ← 类纸质书风格。正文靠左、首行缩进、图片缩小、标题层次更鲜明
 */
export type ReadingStyle = 'centered' | 'indented'

export interface ReaderSettings {
  tocMode: TocMode
  width: WidthMode
  readingStyle: ReadingStyle
}

const DEFAULTS: ReaderSettings = {
  tocMode: 'smart',
  width: 'normal',
  readingStyle: 'centered',
}

const KEY = 'reader-settings-v2'

function load(): ReaderSettings {
  if (typeof localStorage === 'undefined') return { ...DEFAULTS }
  try {
    const raw = localStorage.getItem(KEY)
    if (!raw) return { ...DEFAULTS }
    const parsed = JSON.parse(raw) as Partial<ReaderSettings>
    return { ...DEFAULTS, ...parsed }
  } catch {
    return { ...DEFAULTS }
  }
}

const settings = reactive<ReaderSettings>(load())
const fonts = useFonts()

const widthMap: Record<WidthMode, string> = {
  narrow: '680px',
  normal: '680px',
  wide: '920px',
}

function apply(s: ReaderSettings) {
  const root = document.documentElement
  root.style.setProperty('--reader-width', widthMap[s.width])
  root.dataset.toc = s.tocMode
  root.dataset.readerWidth = s.width
}

watch(
  settings,
  (s) => {
    apply(s)
    try {
      localStorage.setItem(KEY, JSON.stringify(s))
    } catch {}
  },
  { immediate: true, deep: true }
)

/* ============== 暴露给组件的统一 API ============== */
export function useReaderSettings() {
  // 计算属性桥接到 useFonts，让外部一处读写
  const fontFamily = computed<FontFamilyKey>({
    get: () => fonts.state.reader.family,
    set: (v) => fonts.setReader(v),
  })
  const fontSize = computed<FontSizeKey>({
    get: () => fonts.state.reader.size,
    set: (v) => fonts.setReaderSize(v),
  })

  return {
    settings,
    fontFamily,
    fontSize,
    options: {
      tocModes: [
        { key: 'smart' as const, label: '浮动', desc: '默认只显示目录按钮，点击展开' },
        { key: 'top' as const, label: '顶部', desc: '在文章顶部显示可展开的目录' },
        { key: 'hidden' as const, label: '隐藏', desc: '不显示大纲' },
      ],
      fontFamilies: fonts.options.families,
      fontSizes: fonts.options.sizes,
      widths: [
        { key: 'narrow' as const, label: '窄' },
        { key: 'normal' as const, label: '中' },
        { key: 'wide' as const, label: '宽' },
      ],
      readingStyles: [
        {
          key: 'centered' as const,
          label: '居中',
          desc: '阅读列居中、标题正文左对齐、不缩进',
        },
        {
          key: 'indented' as const,
          label: '靠左缩进',
          desc: '书页式靠左、段落首行缩进',
        },
      ],
    },
    reset() {
      Object.assign(settings, DEFAULTS)
      // reader scope 同时重置
      fonts.setReader('sans')
      fonts.setReaderSize('md')
    },
  }
}
