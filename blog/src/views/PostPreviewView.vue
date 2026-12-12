<script setup lang="ts">
import { onBeforeUnmount, onMounted, shallowRef, ref } from 'vue'
import { useHead } from '@unhead/vue'
import { postPreviewChannel, type PostPreviewMessage, type PreviewPost } from '@blog/common'
import PostView from './PostView.vue'

const post = shallowRef<PreviewPost>()
const error = ref('')
const origin = ref('')
const listener = new AbortController()
let timeout: number | undefined

useHead(() => ({
  title: post.value ? `预览 · ${post.value.title}` : '文章预览',
  meta: [{ name: 'robots', content: 'noindex, nofollow' }],
}))

onMounted(() => {
  const params = new URLSearchParams(location.hash.slice(1))
  const sender = params.get('origin')
  const nonce = params.get('nonce')
  const embedded = window.parent !== window
  const source: Window | null = embedded ? window.parent : window.opener
  const trusted = import.meta.env.VITE_ADMIN_PREVIEW_ORIGIN || (import.meta.env.DEV ? 'http://127.0.0.1:4191' : '')
  if (!source || !sender || sender !== trusted || !nonce || !/^[a-f0-9]{32}$/.test(nonce)) {
    error.value = '请从后台打开预览。'
    return
  }

  origin.value = sender
  if (!embedded) window.history.replaceState(window.history.state, '', location.pathname + location.search)
  window.addEventListener('message', (event: MessageEvent<PostPreviewMessage>) => {
    if (event.source !== source || event.origin !== sender || event.data?.channel !== postPreviewChannel ||
        event.data.kind !== 'result' || event.data.nonce !== nonce) return
    if (!embedded) {
      listener.abort()
      window.opener = null
    }
    window.clearTimeout(timeout)
    if (event.data.post) post.value = event.data.post
    error.value = event.data.post ? '' : event.data.error || '无法加载预览。'
  }, { signal: listener.signal })

  timeout = window.setTimeout(() => {
    listener.abort()
    window.opener = null
    error.value = '预览已超时，请从后台重试。'
  }, 30_000)
  source.postMessage({ channel: postPreviewChannel, kind: 'ready', nonce } satisfies PostPreviewMessage, sender)
})

onBeforeUnmount(() => {
  listener.abort()
  window.clearTimeout(timeout)
})
</script>

<template>
  <div>
    <p class="preview-label">{{ error ? '显示上一次有效预览' : '文章预览' }}</p>
    <PostView v-if="post" :preview-post="post" :preview-origin="origin" />
    <p v-if="error || !post" role="status" class="preview-label">{{ error || '正在加载…' }}</p>
  </div>
</template>

<style scoped>
.preview-label { margin: 0 0 0.75rem; text-align: center; color: var(--text-muted); font-size: 0.82rem; }
</style>
