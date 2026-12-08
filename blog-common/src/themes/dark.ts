import type { ThemeMeta } from './types'

/**
 * 深色主题：参考 Chrome 设置页（Material 3 深色）。
 * #222222 深灰底（不用纯黑），内容卡片 / 输入框逐级提亮，文字用柔和的灰白，强调色为浅蓝。
 */
export const darkTheme: ThemeMeta = {
  key: 'dark',
  label: '深色',
  dark: true,
  tokens: {
    bg: '#222222',
    'bg-elev': 'rgba(43, 44, 46, 0.9)',
    'bg-elev-strong': '#2b2c2e',
    'bg-soft': 'rgba(227, 227, 227, 0.06)',

    border: '#3c3d3f',
    'border-strong': '#4f5255',

    text: '#e3e3e3',
    'text-muted': '#c7c7c7',
    'text-soft': '#9aa0a6',

    accent: '#a8c7fa',
    'accent-hover': '#c2d7fb',
    'accent-soft': 'rgba(168, 199, 250, 0.14)',
    'on-accent': '#062e6f',

    danger: '#f2b8b5',
    'danger-soft': 'rgba(242, 184, 181, 0.14)',
    warn: '#fdd663',
    'warn-soft': 'rgba(253, 214, 99, 0.12)',
    info: '#7fcfff',
    'info-soft': 'rgba(127, 207, 255, 0.12)',

    'code-bg': '#1b1b1c',

    selection: 'rgba(168, 199, 250, 0.3)',
    'kbd-bg': '#333537',

    'glow-1': 'transparent',
    'glow-2': 'transparent',
    'glow-3': 'transparent',
  },
}
