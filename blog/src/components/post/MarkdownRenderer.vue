<script setup lang="ts">
import { computed, ref } from 'vue'
import { renderMarkdown, safeImageSrc } from '@blog/common'
import { useMarkdownBindings } from './MarkdownRenderer'
import { previewMediaUrl } from '@/utils/previewMedia'

const props = defineProps<{
  /** Markdown 源文本 */
  source: string
  previewOrigin?: string
  previewImages?: Record<string, string>
}>()

const html = computed(() => {
  const rendered = renderMarkdown(props.source)
  if (!props.previewOrigin) return rendered
  const fragment = document.createElement('template')
  fragment.innerHTML = rendered
  for (const image of fragment.content.querySelectorAll('img')) {
    const src = image.getAttribute('src')
    if (src) image.setAttribute('src', safeImageSrc(props.previewImages?.[src] ?? previewMediaUrl(src, props.previewOrigin)))
    image.setAttribute('referrerpolicy', 'no-referrer')
  }
  return fragment.innerHTML
})
const root = ref<HTMLElement | null>(null)
useMarkdownBindings(root, () => html.value)
</script>

<template>
  <div ref="root" class="markdown" v-html="html" />
</template>
