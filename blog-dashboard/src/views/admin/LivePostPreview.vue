<script setup lang="ts">
import { onBeforeUnmount, ref, watch } from 'vue'
import { postPreviewChannel, type PostPreviewMessage } from '@blog/common'
import { previewArticleDraft } from '@/api/content'
import { formatApiError } from '@/api/http'
import { createPostPreview } from './openPostPreview'

const props = defineProps<{ postId: string; draftBranch: string; markdown: string; siteUrl: string }>()
const preview = createPostPreview(props.siteUrl)
const frame = ref<HTMLIFrameElement>()
const ready = ref(false)
const error = ref(preview ? '' : '请配置前台地址后再预览。')
const listener = new AbortController()
let debounce: number | undefined
let request: AbortController | undefined

async function refresh() {
  const child = frame.value?.contentWindow
  if (!preview || !child || listener.signal.aborted) return

  request?.abort()
  const current = new AbortController()
  request = current
  const result: PostPreviewMessage = { channel: postPreviewChannel, kind: 'result', nonce: preview.nonce }
  try {
    result.post = await previewArticleDraft(props.postId, props.markdown, current.signal)
  } catch (e) {
    if (current.signal.aborted) return
    result.error = formatApiError(e, '无法加载预览')
  }
  if (!current.signal.aborted) child.postMessage(result, preview.url.origin)
}

const handshake = preview && window.setTimeout(() => {
  if (!ready.value) error.value = '无法加载阅读页，可使用新标签页预览。'
}, 10_000)

if (preview) window.addEventListener('message', (event: MessageEvent<PostPreviewMessage>) => {
  if (event.source !== frame.value?.contentWindow || event.origin !== preview.url.origin ||
      event.data?.channel !== postPreviewChannel || event.data.kind !== 'ready' || event.data.nonce !== preview.nonce) return
  window.clearTimeout(handshake)
  error.value = ''
  ready.value = true
  void refresh()
}, { signal: listener.signal })

watch([() => props.markdown, () => props.draftBranch], ([, branch], [, previousBranch]) => {
  request?.abort()
  window.clearTimeout(debounce)
  if (!ready.value) return
  if (branch !== previousBranch) void refresh()
  else debounce = window.setTimeout(refresh, 450)
})
onBeforeUnmount(() => {
  listener.abort()
  request?.abort()
  window.clearTimeout(handshake)
  window.clearTimeout(debounce)
})
</script>

<template>
  <p v-if="error" class="preview-error" role="status">{{ error }}</p>
  <iframe v-if="preview" v-show="!error" ref="frame" class="reading-preview"
    :src="preview.url.href" title="博客阅读页实时预览" sandbox="allow-scripts allow-same-origin" referrerpolicy="no-referrer" />
</template>

<style scoped>
.reading-preview { display: block; border: 0; width: 100%; height: 100%; }
.preview-error { margin: .75rem 1rem; color: var(--text-muted); }
</style>
