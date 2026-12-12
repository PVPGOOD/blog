<script setup lang="ts">
import { computed, ref, watch } from 'vue'

const props = defineProps<{ patch: string; left: string; right: string }>()
const mode = ref<'unified' | 'split'>('unified')
const page = ref(0)
const pageSize = 300
const lines = computed(() => props.patch.replace(/\n$/, '').split('\n'))
const sign = (line: string) => line[0] === '+' ? 'added' : line[0] === '-' ? 'removed' : undefined

type Cell = { number: number; text: string; change?: 'added' | 'removed' }
type Row = { left?: Cell; right?: Cell; label?: string }

const splitRows = computed(() => {
  const rows: Row[] = []
  let oldLine = 0
  let newLine = 0
  let inHunk = false
  let removed: Cell[] = []
  let added: Cell[] = []
  let notes: string[] = []

  function flushChanges() {
    const length = Math.max(removed.length, added.length)
    for (let index = 0; index < length; index++)
      rows.push({ left: removed[index], right: added[index] })
    for (const label of notes) rows.push({ label })
    removed = []
    added = []
    notes = []
  }

  for (const line of lines.value) {
    const hunk = /^@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@/.exec(line)
    if (hunk) {
      flushChanges()
      oldLine = Number(hunk[1])
      newLine = Number(hunk[2])
      inHunk = true
      rows.push({ label: line })
    } else if (inHunk) {
      const text = line.slice(1)
      switch (line[0]) {
        case '-': removed.push({ number: oldLine++, text, change: 'removed' }); break
        case '+': added.push({ number: newLine++, text, change: 'added' }); break
        case ' ':
          flushChanges()
          rows.push({ left: { number: oldLine++, text }, right: { number: newLine++, text } })
          break
        case '\\': notes.push(line); break
      }
    }
  }
  flushChanges()
  return rows
})

const pageCount = computed(() => Math.ceil((mode.value === 'unified' ? lines.value.length : splitRows.value.length) / pageSize))
const visibleLines = computed(() => lines.value.slice(page.value * pageSize, (page.value + 1) * pageSize))
const visibleRows = computed(() => splitRows.value.slice(page.value * pageSize, (page.value + 1) * pageSize))
watch([mode, () => props.patch], () => { page.value = 0 })
</script>

<template>
  <div v-if="patch" class="diff-view">
    <div class="diff-toolbar">
      <div class="toolbar-segments" role="group" aria-label="差异视图">
        <button class="op toolbar quiet" type="button" :aria-pressed="mode === 'unified'" @click="mode = 'unified'">逐行 + / −</button>
        <button class="op toolbar quiet" type="button" :aria-pressed="mode === 'split'" @click="mode = 'split'">左右对照</button>
      </div>
      <div v-if="pageCount > 1" class="pagination">
        <button class="op toolbar quiet" type="button" :disabled="page === 0" @click="page--">上一页</button>
        <small class="muted">{{ page + 1 }} / {{ pageCount }}</small>
        <button class="op toolbar quiet" type="button" :disabled="page + 1 >= pageCount" @click="page++">下一页</button>
      </div>
    </div>
    <pre v-if="mode === 'unified'" class="patch" aria-label="逐行差异"><span v-for="(line, index) in visibleLines" :key="index"
      class="patch-line" :data-change="sign(line)">{{ line || ' ' }}</span></pre>
    <div v-else class="patch split" role="group" aria-label="左右差异">
      <div class="patch-row split-labels"><span>{{ left }}</span><span>{{ right }}</span></div>
      <template v-for="(row, index) in visibleRows" :key="index">
        <div v-if="row.label" class="patch-line muted">{{ row.label }}</div>
        <div v-else class="patch-row">
          <div v-for="(cell, side) in [row.left, row.right]" :key="side" class="patch-cell" :data-change="cell?.change">
            <span class="line-number">{{ cell?.number }}</span><span>{{ cell?.text || ' ' }}</span>
          </div>
        </div>
      </template>
    </div>
  </div>
  <p v-else class="muted">这两个版本没有差异。</p>
</template>

<style scoped>
.diff-toolbar, .pagination { display: flex; flex-wrap: wrap; align-items: center; gap: .4rem; }
.diff-toolbar { justify-content: space-between; margin-bottom: .5rem; }
.patch { margin: 0; overflow: auto; border: 1px solid var(--border); border-radius: .45rem; font: .8rem/1.55 var(--font-code); }
.patch-line { display: block; padding-inline: .5rem; min-height: 1.55em; white-space: pre-wrap; overflow-wrap: anywhere; }
.patch-row { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); }
.patch-cell { display: flex; gap: .45rem; padding-inline: .45rem; white-space: pre-wrap; overflow-wrap: anywhere; }
.patch-cell:last-child, .split-labels span:last-child { border-inline-start: 1px solid var(--border); }
.line-number { flex: 0 0 3ch; color: var(--text-soft); text-align: end; user-select: none; }
.split-labels { position: sticky; top: 0; border-bottom: 1px solid var(--border); background: var(--bg-elev-strong); }
.split-labels span { padding: .35rem .55rem; }
[data-change='added'] { background: color-mix(in srgb, #448568 15%, var(--bg-elev-strong)); }
[data-change='removed'] { background: color-mix(in srgb, var(--danger) 12%, var(--bg-elev-strong)); }
</style>
