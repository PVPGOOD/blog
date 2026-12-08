import { ref, watch } from 'vue'
import { getTheme, type ThemeKey } from '@blog/common'

const key = 'blog-dashboard-theme'
const initial: ThemeKey = localStorage.getItem(key) === 'dark' ? 'dark' : 'light'

export const theme = ref<ThemeKey>(initial)

function applyTheme(value: ThemeKey) {
  const { tokens, dark } = getTheme(value)
  for (const [name, color] of Object.entries(tokens)) {
    document.documentElement.style.setProperty(`--${name}`, color)
  }
  document.documentElement.dataset.theme = value
  document.documentElement.style.colorScheme = dark ? 'dark' : 'light'
}

watch(theme, (value) => {
  applyTheme(value)
  localStorage.setItem(key, value)
}, { immediate: true })

export function toggleTheme() {
  theme.value = theme.value === 'dark' ? 'light' : 'dark'
}
