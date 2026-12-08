/**
 * 静态图片优化脚本：把指定的 jpg/png 转为 webp，输出到同目录。
 *
 * 用法：
 *   node scripts/optimize-images.cjs public/avatar.jpg
 *   node scripts/optimize-images.cjs public                     # 递归处理目录
 *
 * 选项：
 *   --quality=82     webp 质量（默认 82）
 *   --keep-original  保留原 jpg/png（默认保留；删除请加 --rm）
 *
 * 仅处理 .jpg/.jpeg/.png；已存在的 .webp 跳过；已经是 webp 的源跳过。
 */

const fs = require('fs/promises')
const path = require('path')
const sharp = require('sharp')

function parseArgs(argv) {
  const args = { targets: [], quality: 82, rm: false }
  for (const a of argv.slice(2)) {
    if (a.startsWith('--quality=')) args.quality = parseInt(a.slice(10), 10)
    else if (a === '--rm') args.rm = true
    else if (!a.startsWith('-')) args.targets.push(a)
  }
  if (args.targets.length === 0) {
    console.error('Usage: optimize-images.cjs <file_or_dir> [...] [--quality=82] [--rm]')
    process.exit(1)
  }
  return args
}

async function walk(p) {
  const stat = await fs.stat(p)
  if (stat.isFile()) return [p]
  const entries = await fs.readdir(p, { withFileTypes: true })
  const out = []
  for (const e of entries) {
    const full = path.join(p, e.name)
    if (e.isDirectory()) out.push(...(await walk(full)))
    else out.push(full)
  }
  return out
}

function isConvertable(p) {
  const ext = path.extname(p).toLowerCase()
  return ext === '.jpg' || ext === '.jpeg' || ext === '.png'
}

async function convertOne(src, opts) {
  const ext = path.extname(src)
  const dst = src.slice(0, -ext.length) + '.webp'

  // 已有 webp 跳过
  try {
    await fs.access(dst)
    return { src, dst, status: 'skipped (webp exists)' }
  } catch {}

  const srcStat = await fs.stat(src)
  const info = await sharp(src)
    .webp({ quality: opts.quality, effort: 6 })
    .toFile(dst)

  const saved = ((1 - info.size / srcStat.size) * 100).toFixed(1)

  if (opts.rm) await fs.unlink(src)

  return {
    src,
    dst,
    status: `${srcStat.size} -> ${info.size} bytes (saved ${saved}%${opts.rm ? ', original removed' : ''})`,
  }
}

async function main() {
  const opts = parseArgs(process.argv)
  const files = []
  for (const t of opts.targets) {
    files.push(...(await walk(t)))
  }
  const targets = files.filter(isConvertable)

  if (targets.length === 0) {
    console.log('No jpg/png files to convert.')
    return
  }

  console.log(`Converting ${targets.length} file(s) at q=${opts.quality}...`)
  let total = { srcBytes: 0, dstBytes: 0, converted: 0 }
  for (const f of targets) {
    try {
      const r = await convertOne(f, opts)
      console.log(`  ${path.relative(process.cwd(), r.src)} -> ${path.basename(r.dst)}  [${r.status}]`)
      if (r.status.includes('->')) {
        const m = r.status.match(/^(\d+) -> (\d+)/)
        if (m) {
          total.srcBytes += parseInt(m[1], 10)
          total.dstBytes += parseInt(m[2], 10)
          total.converted++
        }
      }
    } catch (e) {
      console.error(`  ${f}: ${e.message}`)
    }
  }

  if (total.converted > 0) {
    const totalSaved = ((1 - total.dstBytes / total.srcBytes) * 100).toFixed(1)
    console.log(`\nDone. ${total.converted} file(s), ${total.srcBytes} -> ${total.dstBytes} bytes (saved ${totalSaved}%).`)
  }
}

main().catch((e) => {
  console.error(e)
  process.exit(1)
})
