/** 坐标轴刻度：0 起、取「好看」的步长（1/2/5×10^n），返回 [0, step, 2·step, …, max] */
export function niceTicks(maxValue: number, count = 4): number[] {
  if (maxValue <= 0) return [0, 1]
  const rough = Math.max(1, maxValue / count)
  const pow = 10 ** Math.floor(Math.log10(rough))
  const step = [1, 2, 5, 10].map((m) => m * pow).find((s) => s >= rough) ?? 10 * pow
  const ticks: number[] = []
  for (let v = 0; v <= maxValue + step * 0.001; v += step) ticks.push(Math.round(v * 1e6) / 1e6)
  if (ticks[ticks.length - 1]! < maxValue) ticks.push(ticks[ticks.length - 1]! + step)
  return ticks
}

/** 2026-09-15 → 09-15 */
export const shortDay = (iso: string) => iso.slice(5)

export function formatNumber(n: number): string {
  if (n >= 10000) return `${(n / 10000).toFixed(n >= 100000 ? 0 : 1)}万`
  return n.toLocaleString('zh-CN')
}
