import type { ThemeMeta } from './types'

/**
 * 浅色主题：参考 Chrome 设置页（Material 3 浅色）。
 * 淡蓝灰底 + 白色内容卡片，中性灰文字，强调色为 Google 蓝。
 */
export const lightTheme: ThemeMeta = {
  key: 'light',
  label: '浅色',
  dark: false,
  tokens: {
    bg: '#f8fafd',
    'bg-elev': 'rgba(255, 255, 255, 0.85)',
    'bg-elev-strong': '#ffffff',
    'bg-soft': 'rgba(11, 87, 208, 0.04)',

    border: '#dde3ea',
    'border-strong': '#c4c7c5',

    text: '#1f1f1f',
    'text-muted': '#444746',
    'text-soft': '#5f6368',

    accent: '#0b57d0',
    'accent-hover': '#0842a0',
    'accent-soft': 'rgba(11, 87, 208, 0.08)',
    'on-accent': '#ffffff',

    danger: '#b3261e',
    'danger-soft': 'rgba(179, 38, 30, 0.08)',
    warn: '#8a5a00',
    'warn-soft': 'rgba(242, 153, 0, 0.1)',
    info: '#0b57d0',
    'info-soft': 'rgba(11, 87, 208, 0.08)',

    'code-bg': '#f0f4f9',

    selection: 'rgba(11, 87, 208, 0.18)',
    'kbd-bg': '#e9eef6',

    'glow-1': 'rgba(11, 87, 208, 0.06)',
    'glow-2': 'rgba(11, 87, 208, 0.05)',
    'glow-3': 'rgba(120, 170, 230, 0.12)',
  },
}
