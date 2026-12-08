import { lightTheme } from './light'
import { darkTheme } from './dark'
import type { ThemeKey, ThemeMeta } from './types'

export type { ThemeKey, ThemeMeta, ThemeTokens } from './types'

export const themes: Record<ThemeKey, ThemeMeta> = {
  light: lightTheme,
  dark: darkTheme,
}

export const themeOrder: ThemeKey[] = ['light', 'dark']

export function getTheme(key: ThemeKey): ThemeMeta {
  return themes[key] ?? lightTheme
}
