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
  const opener: Window | null = window.opener
  const trusted = import.meta.env.VITE_ADMIN_PREVIEW_ORIGIN || (import.meta.env.DEV ? 'http://127.0.0.1:4191' : '')
  if (!opener || !sender || sender !== trusted || !nonce || !/^[a-f0-9]{32}$/.test(nonce)) {
    error.value = '请从后台打开预览。'
    return
  }

  origin.value = sender
  window.history.replaceState(window.history.state, '', location.pathname + location.search)
  window.addEventListener('message', (event: MessageEvent<PostPreviewMessage>) => {
    if (event.source !== opener || event.origin !== sender || event.data?.channel !== postPreviewChannel ||
        event.data.kind !== 'result' || event.data.nonce !== nonce) return
    listener.abort()
    window.clearTimeout(timeout)
    window.opener = null
    post.value = event.data.post
    if (!post.value) error.value = event.data.error || '无法加载预览。'
  }, { signal: listener.signal })

  timeout = window.setTimeout(() => {
    listener.abort()
    window.opener = null
    error.value = '预览已超时，请从后台重试。'
  }, 30_000)
  opener.postMessage({ channel: postPreviewChannel, kind: 'ready', nonce } satisfies PostPreviewMessage, sender)
})

onBeforeUnmount(() => {
  listener.abort()
  window.clearTimeout(timeout)
})
</script>

<template>
  <div>
    <p class="preview-label">文章预览</p>
    <PostView v-if="post" :preview-post="post" :preview-origin="origin" />
    <p v-else role="status" class="preview-label">{{ error || '正在加载…' }}</p>
  </div>
</template>

<style scoped>
.preview-label { margin: 0 0 0.75rem; text-align: center; color: var(--text-muted); font-size: 0.82rem; }
</style>
