<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue'
import { stageArticleImage } from '@/api/content'
import { formatApiError } from '@/api/http'
import LivePostPreview from './LivePostPreview.vue'

const props = defineProps<{
  postId: string; draftBranch: string; siteUrl: string; disabled: boolean; readOnly: boolean; publishedBranch: string
}>()
const emit = defineEmits<{ uploading: [value: boolean] }>()
const text = defineModel<string>({ required: true })
const mode = ref<'edit' | 'split' | 'preview'>(window.matchMedia('(max-width: 850px)').matches ? 'edit' : 'split')
const viewMode = computed(() => props.readOnly ? 'split' : mode.value)
const previewOpened = ref(viewMode.value !== 'edit')
watch(viewMode, (next) => { if (next !== 'edit') previewOpened.value = true })
const editor = ref<HTMLTextAreaElement>()
const picker = ref<HTMLInputElement>()
const tools = ref<HTMLDetailsElement>()
const panes = ref<HTMLElement>()
const uploading = ref(false)
const status = ref('')
const failure = ref('')
const split = ref(50)
const height = ref<number>()
const zoom = ref(100)
const drag = ref<{ kind: 'split' | 'height'; pointer: number; x: number; y: number; split: number; height: number }>()
let leaveOnTab = false
const indent = '  '
const clamp = (value: number, min: number, max: number) => Math.min(max, Math.max(min, value))

function startDrag(event: PointerEvent, kind: 'split' | 'height') {
  if (!panes.value || event.button !== 0 || drag.value) return
  const handle = event.currentTarget as HTMLElement
  handle.setPointerCapture(event.pointerId)
  drag.value = { kind, pointer: event.pointerId, x: event.clientX, y: event.clientY,
    split: split.value, height: panes.value.clientHeight }
}

function moveDrag(event: PointerEvent) {
  const active = drag.value
  if (!active || active.pointer !== event.pointerId || !panes.value) return
  if (active.kind === 'split') {
    split.value = clamp(Math.round(active.split + (event.clientX - active.x) / panes.value.clientWidth * 100), 20, 80)
  } else {
    height.value = clamp(active.height + event.clientY - active.y, 320, 1600)
  }
}

function finishDrag(event: PointerEvent) {
  if (drag.value?.pointer === event.pointerId) drag.value = undefined
}

function resizeSplit(event: KeyboardEvent) {
  const changes: Record<string, number> = { ArrowLeft: split.value - 5, ArrowRight: split.value + 5, Home: 20, End: 80 }
  const next = changes[event.key]
  if (next === undefined) return
  event.preventDefault()
  split.value = clamp(next, 20, 80)
}

function resizeHeight(event: KeyboardEvent) {
  if (event.key !== 'ArrowUp' && event.key !== 'ArrowDown') return
  event.preventDefault()
  height.value = clamp((panes.value?.clientHeight ?? 480) + (event.key === 'ArrowDown' ? 32 : -32), 320, 1600)
}

function changeZoom(amount: number) {
  zoom.value = clamp(zoom.value + amount, 50, 150)
}

function replace(area: HTMLTextAreaElement, start: number, end: number, value: string, from: number, to = from) {
  const expected = area.value.slice(0, start) + value + area.value.slice(end)
  area.setSelectionRange(start, end)
  // 保留浏览器原生撤销；不支持时直接更新输入区。
  document.execCommand('insertText', false, value)
  if (area.value !== expected) area.value = expected
  text.value = expected
  area.setSelectionRange(from, to)
}

function handleKey(event: KeyboardEvent) {
  if (event.key === 'Escape') leaveOnTab = true
  else if (event.key !== 'Tab') leaveOnTab = false
  if (event.key !== 'Tab' || event.ctrlKey || event.metaKey || event.altKey || event.isComposing) return
  if (leaveOnTab) {
    leaveOnTab = false
    return
  }
  const area = editor.value
  if (!area) return
  event.preventDefault()
  const { selectionStart: start, selectionEnd: end, value } = area
  if (!event.shiftKey && start === end) {
    replace(area, start, end, indent, start + indent.length)
    return
  }
  const first = start === 0 ? 0 : value.lastIndexOf('\n', start - 1) + 1
  const lastLine = end > start && value[end - 1] === '\n' ? end - 1 : end
  const nextBreak = value.indexOf('\n', lastLine)
  const last = nextBreak < 0 ? value.length : nextBreak
  const lines = value.slice(first, last).split('\n')
  const changes = lines.map(line => event.shiftKey ? -(line.match(/^(?:\t| {1,2})/)?.[0].length ?? 0) : indent.length)
  if (changes.every(change => change === 0)) return
  const firstChange = changes[0] ?? 0
  const totalChange = changes.reduce((sum, change) => sum + change, 0)
  const newStart = Math.max(first, start + firstChange)
  const newEnd = start === end ? newStart : Math.max(newStart, end + totalChange)
  const replacement = lines.map((line, i) => event.shiftKey ? line.slice(-(changes[i] ?? 0)) : indent + line).join('\n')
  replace(area, first, last, replacement, newStart, newEnd)
}

async function copy(value: string, feedback: string) {
  if (tools.value) tools.value.open = false
  status.value = failure.value = ''
  try {
    if (navigator.clipboard?.writeText) await navigator.clipboard.writeText(value)
    else {
      const field = document.createElement('textarea')
      field.value = value
      field.style.position = 'fixed'
      field.style.opacity = '0'
      document.body.append(field)
      field.select()
      try {
        if (!document.execCommand('copy')) throw new Error('复制失败')
      } finally {
        field.remove()
      }
    }
    status.value = feedback
  } catch {
    failure.value = '复制失败，可选中文字后手动复制。'
  }
}

function paste(event: ClipboardEvent) {
  const files = Array.from(event.clipboardData?.files ?? []).filter(file => file.type.startsWith('image/'))
  if (!files.length) return
  event.preventDefault()
  void insertImages(files)
}

function selectImages(event: Event) {
  const input = event.target as HTMLInputElement
  const files = Array.from(input.files ?? [])
  input.value = ''
  if (files.length) void insertImages(files)
}

function pickImages() {
  picker.value?.click()
  if (tools.value) tools.value.open = false
}

async function insertImages(files: File[]) {
  if (props.disabled || uploading.value) return
  if (files.some(file => file.size > 2 * 1024 * 1024)) {
    failure.value = '单张图片不能超过 2 MB。'
    return
  }
  const start = editor.value?.selectionStart ?? text.value.length
  const end = editor.value?.selectionEnd ?? text.value.length
  uploading.value = true
  emit('uploading', true)
  status.value = failure.value = ''
  const paths: string[] = []
  try {
    for (const file of files) paths.push((await stageArticleImage(props.postId, file)).path)
  } catch (e) {
    failure.value = formatApiError(e, '图片上传失败')
  } finally {
    uploading.value = false
    emit('uploading', false)
  }
  if (!paths.length) return
  if (mode.value === 'preview') mode.value = 'edit'
  await nextTick()
  const area = editor.value
  if (!area || props.disabled) return
  const padding = start > 0 && text.value[start - 1] !== '\n' ? '\n\n' : ''
  const suffix = end < text.value.length && text.value[end] !== '\n' ? '\n\n' : '\n'
  const insertion = padding + paths.map(path => `![图片](${path})`).join('\n\n') + suffix
  area.focus()
  replace(area, start, end, insertion, start + insertion.length)
}
</script>

<template>
  <section class="markdown-editor" aria-label="Markdown 编辑器">
    <div class="editor-bar">
      <span v-if="readOnly" class="reference-label"><code>{{ publishedBranch }}</code> <span>已发布 · 对照基准</span></span>
      <div v-else class="toolbar-segments" role="group" aria-label="视图">
        <button class="op toolbar quiet" :aria-pressed="mode === 'edit'" type="button" @click="mode = 'edit'">编辑</button>
        <button class="op toolbar quiet split-mode" :aria-pressed="mode === 'split'" type="button" @click="mode = 'split'">分栏</button>
        <button class="op toolbar quiet" :aria-pressed="mode === 'preview'" type="button" @click="mode = 'preview'">预览</button>
      </div>
      <details v-if="!readOnly" ref="tools" class="tools-menu">
        <summary class="op toolbar quiet square" aria-label="编辑工具" title="编辑工具">⋯</summary>
        <div class="toolbar-menu">
          <button class="op toolbar quiet" :disabled="disabled || uploading" type="button" @click="pickImages">插入图片</button>
          <button class="op toolbar quiet" :disabled="!text" type="button" @click="copy(text, 'Markdown 已复制')">复制 Markdown</button>
        </div>
      </details>
      <input ref="picker" hidden multiple type="file" accept="image/png,image/jpeg,image/gif,image/webp" @change="selectImages" />
    </div>
    <div ref="panes" class="panes" :data-mode="viewMode" :data-reference="readOnly" :data-resizing="drag?.kind" :style="{
      '--editor-split': `${split}%`, '--editor-height': height === undefined ? undefined : `${height}px`
    }">
      <div v-show="viewMode !== 'preview'" id="markdown-pane" class="source-pane">
        <span v-if="readOnly" class="pane-label" id="published-source-label">已发布 Markdown</span>
        <label v-else for="article-markdown">Markdown</label>
        <pre v-if="readOnly" class="reference-source" aria-labelledby="published-source-label" tabindex="0">{{ text }}</pre>
        <textarea v-else id="article-markdown" ref="editor" v-model="text" spellcheck="false" :disabled="disabled || uploading"
          aria-describedby="editor-shortcuts" @keydown="handleKey" @paste="paste" />
      </div>
      <div v-if="viewMode === 'split'" class="splitter" role="separator" tabindex="0" aria-label="调整编辑和预览的比例"
        aria-orientation="vertical" aria-controls="markdown-pane" :aria-valuemin="20" :aria-valuemax="80"
        :aria-valuenow="split" title="拖动调整比例，双击复位" @pointerdown="startDrag($event, 'split')"
        @pointermove="moveDrag" @lostpointercapture="finishDrag" @keydown="resizeSplit" @dblclick="split = 50" />
      <div v-if="previewOpened" v-show="viewMode !== 'edit'" class="preview-pane">
        <span class="pane-label">{{ readOnly ? '发布版预览' : '实时预览' }}</span>
        <div class="preview-viewport">
          <div class="preview-scale" :style="{ '--preview-scale': zoom / 100 }">
            <LivePostPreview :post-id="postId" :draft-branch="draftBranch" :site-url="siteUrl" :markdown="text" />
          </div>
        </div>
      </div>
    </div>
    <div class="editor-foot">
      <div class="editor-info">
        <span v-if="failure" class="err" role="alert">{{ failure }}</span>
        <span v-else-if="uploading || status" role="status">{{ uploading ? '正在上传图片…' : status }}</span>
        <span v-if="readOnly">只读。新建或选择一个草稿分支后即可编辑。</span>
        <span v-else v-show="!failure && !uploading && !status" id="editor-shortcuts" title="Esc 后按 Tab 可跳出编辑区">Ctrl / ⌘ + S 保存 · Tab / Shift + Tab 缩进 · 可粘贴图片</span>
      </div>
      <div class="preview-controls">
        <div v-if="viewMode !== 'edit'" class="toolbar-segments zoom-tools" :data-mode="readOnly ? 'preview' : viewMode" role="group" aria-label="预览缩放">
          <button class="op toolbar quiet square" type="button" aria-label="缩小预览" :disabled="zoom <= 50" @click="changeZoom(-10)">−</button>
          <button class="op toolbar quiet" type="button" title="恢复原始大小" aria-label="重置缩放" @click="zoom = 100">{{ zoom }}%</button>
          <button class="op toolbar quiet square" type="button" aria-label="放大预览" :disabled="zoom >= 150" @click="changeZoom(10)">+</button>
        </div>
        <button class="resize-handle" type="button" aria-label="调整编辑区高度"
          title="拖动调整高度，双击复位" @pointerdown="startDrag($event, 'height')" @pointermove="moveDrag"
          @lostpointercapture="finishDrag" @keydown="resizeHeight" @dblclick="height = undefined" />
      </div>
    </div>
  </section>
</template>

<style scoped>
.markdown-editor { border: 1px solid var(--border); border-radius: var(--radius); background: var(--bg-elev); }
.editor-bar, .editor-foot { display: flex; justify-content: space-between; align-items: center; flex-wrap: wrap; gap: .4rem 1rem; padding: .35rem .65rem; }
.editor-bar { border-bottom: 1px solid var(--border); }
.reference-label { display: flex; gap: .55rem; align-items: center; padding: .25rem; color: var(--text-muted); font-size: .8rem; }
.reference-label code { color: var(--text); }
.tools-menu { position: relative; margin-inline-start: auto; }
.panes { display: grid; height: var(--editor-height, clamp(26rem, 62vh, 56rem)); }
.panes[data-mode='split'] { grid-template-columns: minmax(0, var(--editor-split)) .5rem minmax(0, 1fr); }
.panes[data-resizing] { user-select: none; }
.panes[data-resizing] .preview-viewport { pointer-events: none; }
.source-pane, .preview-pane { display: grid; grid-template-rows: auto minmax(0, 1fr); min-width: 0; min-height: 0; }
.splitter { cursor: col-resize; touch-action: none; border-inline-start: 1px dashed var(--border-strong); }
.splitter:hover, .splitter:focus-visible, .panes[data-resizing='split'] .splitter { background: var(--bg-soft); border-inline-start: 1px solid var(--border-strong); }
.source-pane label, .pane-label { padding: .75rem 1rem .35rem; color: var(--text-soft); font-size: .73rem; }
.source-pane textarea { display: block; width: 100%; height: 100%; box-sizing: border-box; padding: .65rem 1rem; border: 0; border-radius: 0; resize: none; background: transparent; color: var(--text); font: .9rem/1.75 var(--font-code); tab-size: 2; }
.source-pane textarea:focus-visible { outline: 1px solid var(--border-strong); outline-offset: -1px; }
.reference-source { overflow: auto; margin: 0; padding: .65rem 1rem; color: var(--text-muted);
  white-space: pre-wrap; overflow-wrap: anywhere; font: .86rem/1.65 var(--font-code); }
.preview-viewport { overflow: hidden; }
.preview-scale { width: calc(100% / var(--preview-scale)); height: calc(100% / var(--preview-scale)); transform: scale(var(--preview-scale)); transform-origin: top left; }
.editor-foot { border-top: 1px solid var(--border); color: var(--text-soft); font-size: .72rem; }
.editor-foot .err { margin: 0; }
.preview-controls { display: flex; align-items: center; gap: .25rem; margin-inline-start: auto; }
.zoom-tools { font-variant-numeric: tabular-nums; }
.resize-handle { width: 1.5rem; height: 1.5rem; padding: 0; border: 0; border-radius: var(--radius); background: transparent; color: var(--text-soft); cursor: ns-resize; touch-action: none; }
.resize-handle::before { content: ''; display: block; width: .55rem; height: .55rem; margin: .55rem 0 0 .55rem; border: 1px solid currentColor; border-top: 0; border-left: 0; }
.resize-handle:hover { background: var(--bg-soft); }
@media (max-width: 850px) {
  .split-mode, .splitter, .panes[data-mode='split'] .preview-pane, .zoom-tools[data-mode='split'] { display: none; }
  .panes[data-mode='split'] { grid-template-columns: minmax(0, 1fr); }
  .panes[data-reference='true'] { grid-template-rows: minmax(0, 1fr) minmax(0, 2fr); }
  .panes[data-reference='true'] .preview-pane { display: grid; border-top: 1px solid var(--border); }
}
</style>
