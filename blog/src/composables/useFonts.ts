import { reactive, watch } from 'vue'

/* ============================================================
 * 全局字体系统
 *
 * 维护两个独立 scope，每个都包含 family + size：
 *   site   ← 站点 UI（导航 / 列表 / 卡片 / Tags / Categories ...）
 *   reader ← 阅读体（PostView 内一切）
 *
 * 每个 scope 通过 CSS 变量暴露 3 个语义角色：
 *   --{scope}-display  ← UI、标题、元信息
 *   --{scope}-body     ← 正文 / 描述
 *   --{scope}-size     ← 基准字号（rem）
 *
 * 使用方：
 *   - 站点 UI 不需要任何额外 class，自动继承 :root 上的 --font-display
 *   - 阅读区在 .reader-scope 容器里，--font-display 自动切到 reader scope
 *   - 代码块永远 var(--font-code)，独立于两个 scope
 * ============================================================ */

export type FontFamilyKey = 'sans' | 'yahei' | 'serif' | 'mono' | 'sourceHanSans' | 'sourceHanSerif'
export type FontSizeKey = 'sm' | 'md' | 'lg' | 'xl'

export const FONT_FAMILIES: Record<FontFamilyKey, string> = {
  sans: "'Inter', system-ui, -apple-system, 'Segoe UI', Roboto, 'PingFang SC', 'Hiragino Sans GB', 'Microsoft YaHei', sans-serif",
  yahei:
    "'Microsoft YaHei', '微软雅黑', 'PingFang SC', 'Hiragino Sans GB', 'Noto Sans CJK SC', system-ui, sans-serif",
  sourceHanSans:
    "'Source Han Sans SC', 'Noto Sans SC', 'Noto Sans CJK SC', 'Microsoft YaHei', sans-serif",
  sourceHanSerif:
    "'Source Han Serif SC', 'Noto Serif SC', 'Noto Serif CJK SC', 'Songti SC', serif",
  serif:
    "'Source Serif 4', 'Source Serif Pro', 'Noto Serif SC', 'Songti SC', 'STSong', Georgia, serif",
  mono: "'Maple Mono', 'JetBrains Mono', ui-monospace, SFMono-Regular, Menlo, Consolas, 'Microsoft YaHei', monospace",
}

/** 字体基准大小（应用到 body 与 markdown 容器） */
export const FONT_SIZES: Record<FontSizeKey, string> = {
  sm: '15px',
  md: '16px',
  lg: '17px',
  xl: '18.5px',
}

/** 阅读区基准字号（更倾向偏大一档，便于长文阅读） */
export const READER_FONT_SIZES: Record<FontSizeKey, string> = {
  sm: '0.98rem',
  md: '1.08rem',
  lg: '1.16rem',
  xl: '1.25rem',
}

interface ScopeState {
  family: FontFamilyKey
  size: FontSizeKey
}

interface FontState {
  site: ScopeState
  reader: ScopeState
}

const KEY = 'font-state-v3'

const DEFAULTS: FontState = {
  site: { family: 'sourceHanSans', size: 'md' },
  reader: { family: 'sourceHanSans', size: 'md' },
}

function normalizeFamily(value: unknown): FontFamilyKey {
  if (value === 'sans') return 'sourceHanSans'
  if (value === 'serif') return 'sourceHanSerif'
  if (value === 'yahei' || value === 'mono' || value === 'sourceHanSans' || value === 'sourceHanSerif') {
    return value
  }
  return 'sourceHanSans'
}

function load(): FontState {
  if (typeof localStorage === 'undefined') return structuredClone(DEFAULTS)
  try {
    const raw = localStorage.getItem(KEY)
    if (!raw) return structuredClone(DEFAULTS)
    const parsed = JSON.parse(raw) as Partial<FontState>
    return {
      site: { ...DEFAULTS.site, ...parsed.site, family: normalizeFamily(parsed.site?.family) },
      reader: { ...DEFAULTS.reader, ...parsed.reader, family: normalizeFamily(parsed.reader?.family) },
    }
  } catch {
    return structuredClone(DEFAULTS)
  }
}

const state = reactive<FontState>(load())

function applyScope(scope: 'site' | 'reader', s: ScopeState) {
  const root = document.documentElement
  const family = FONT_FAMILIES[s.family]
  root.style.setProperty(`--${scope}-display`, family)
  root.style.setProperty(`--${scope}-body`, family)
  root.style.setProperty(
    `--${scope}-size`,
    scope === 'reader' ? READER_FONT_SIZES[s.size] : FONT_SIZES[s.size]
  )
  root.dataset[`${scope}Font`] = s.family
  root.dataset[`${scope}Size`] = s.size
}

function applyAll(s: FontState) {
  applyScope('site', s.site)
  applyScope('reader', s.reader)
}

watch(
  state,
  (s) => {
    applyAll(s)
    try {
      localStorage.setItem(KEY, JSON.stringify(s))
    } catch {}
  },
  { immediate: true, deep: true }
)

/* ============== 选项数据 ============== */

const SITE_FAMILY_OPTIONS: { key: FontFamilyKey; label: string; sample: string }[] = [
  { key: 'yahei', label: '微软雅黑', sample: 'Aa' },
  { key: 'sourceHanSans', label: '思源黑体', sample: 'Aa' },
  { key: 'sourceHanSerif', label: '思源宋体', sample: 'Aa' },
  { key: 'mono', label: 'Maple', sample: 'Aa' },
]

const READER_FAMILY_OPTIONS: { key: FontFamilyKey; label: string; sample: string }[] = [
  { key: 'yahei', label: '微软雅黑', sample: 'Aa' },
  { key: 'sourceHanSans', label: '思源黑体', sample: 'Aa' },
  { key: 'sourceHanSerif', label: '思源宋体', sample: 'Aa' },
  { key: 'mono', label: 'Maple', sample: 'Aa' },
]

const SIZE_OPTIONS: { key: FontSizeKey; label: string; preview: string }[] = [
  { key: 'sm', label: '小', preview: '0.85rem' },
  { key: 'md', label: '中', preview: '1rem' },
  { key: 'lg', label: '大', preview: '1.15rem' },
  { key: 'xl', label: '特大', preview: '1.3rem' },
]

export function useFonts() {
  return {
    state,
    options: {
      families: SITE_FAMILY_OPTIONS,
      siteFamilies: SITE_FAMILY_OPTIONS,
      readerFamilies: READER_FAMILY_OPTIONS,
      sizes: SIZE_OPTIONS,
    },
    setSite(family: FontFamilyKey) { state.site.family = family },
    setSiteSize(size: FontSizeKey) { state.site.size = size },
    setReader(family: FontFamilyKey) { state.reader.family = family },
    setReaderSize(size: FontSizeKey) { state.reader.size = size },
    reset() {
      Object.assign(state.site, DEFAULTS.site)
      Object.assign(state.reader, DEFAULTS.reader)
    },
  }
}
