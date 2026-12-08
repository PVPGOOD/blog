import { describe, expect, it } from 'vitest'
import { avatarHue, avatarLetter } from '../src'

describe('format', () => {
  it('avatarHue 对同一输入稳定且在 0-359', () => {
    expect(avatarHue('张三')).toBe(avatarHue('张三'))
    for (const s of ['', 'a', '很长的名字'.repeat(20)]) expect(avatarHue(s)).toBeGreaterThanOrEqual(0), expect(avatarHue(s)).toBeLessThan(360)
  })
  it('avatarLetter 取首字，英文大写', () => {
    expect(avatarLetter('  bob')).toBe('B')
    expect(avatarLetter('张三')).toBe('张')
    expect(avatarLetter('')).toBe('?')
  })
})
