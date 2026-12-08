/**
 * 主题颜色 token 定义
 *
 * 每个主题导出同一组语义键，UI 层通过 var(--token) 引用。
 * 增加新主题：新建一个 token 对象，在 useThemes 注册即可。
 */

export interface ThemeTokens {
  /* 背景层 */
  bg: string
  'bg-elev': string
  'bg-elev-strong': string
  'bg-soft': string

  /* 边框 */
  border: string
  'border-strong': string

  /* 文本 */
  text: string
  'text-muted': string
  'text-soft': string

  /* 主色 */
  accent: string
  'accent-hover': string
  'accent-soft': string
  /** 在 accent 背景上的前景色（按钮文字、徽章字色） */
  'on-accent': string

  /* 状态色（错误 / 警告 / 信息）—— 与 accent 区分开 */
  danger: string
  'danger-soft': string
  warn: string
  'warn-soft': string
  info: string
  'info-soft': string

  /* 代码 */
  'code-bg': string

  /* 选区 / 键帽 */
  selection: string
  'kbd-bg': string

  /* 装饰光晕（毛玻璃背景的色斑） */
  'glow-1': string
  'glow-2': string
  'glow-3': string
}

export type ThemeKey = 'light' | 'dark'

export interface ThemeMeta {
  key: ThemeKey
  label: string
  /** 是否暗色：用于设置 color-scheme，影响表单原生控件配色 */
  dark: boolean
  tokens: ThemeTokens
}
