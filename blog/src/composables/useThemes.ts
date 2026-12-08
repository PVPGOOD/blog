import { ref, watch } from 'vue'
import { getTheme, type ThemeKey } from '@blog/common'

/* ============================================================
 * 主题系统
 *
 * 设计原则：
 *   - 主题颜色来自 @blog/common（themes），每个主题是一组语义 token，与后台共用
 *   - useThemes 把当前主题 token 注入为 :root 上的 CSS 变量
 *   - UI 层永远写 var(--bg) / var(--text) / var(--accent) 等语义变量
 *   - 增加新主题：在 blog-common/src/themes/ 里维护，并在两个前端验证
 *
 * 持久化：localStorage key = 'theme-v2'
 * 初次访问：跟随系统 prefers-color-scheme
 * ============================================================ */

const KEY = 'theme-v2'

function loadInitial(): ThemeKey {
  if (typeof localStorage === 'undefined') return 'light'
  try {
    const v = localStorage.getItem(KEY)
    if (v === 'light' || v === 'dark') return v
  } catch {}
  if (typeof window !== 'undefined') {
    return window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light'
  }
  return 'light'
}

const current = ref<ThemeKey>(loadInitial())

function applyTheme(key: ThemeKey) {
  const meta = getTheme(key)
  const root = document.documentElement
  for (const [name, value] of Object.entries(meta.tokens)) {
    root.style.setProperty(`--${name}`, value)
  }
  root.dataset.theme = key
  // 让原生控件（input/select/scrollbar）跟随主题
  root.style.colorScheme = meta.dark ? 'dark' : 'light'
}

watch(
  current,
  (val) => {
    applyTheme(val)
    try {
      localStorage.setItem(KEY, val)
    } catch {}
  },
  { immediate: true }
)

/** 当前主题 ref（直接读取 / 监听用） */
export const theme = current

export function toggleTheme() {
  current.value = current.value === 'dark' ? 'light' : 'dark'
}

