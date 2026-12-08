<script setup lang="ts">
import { computed, ref } from 'vue'
import { renderMarkdown } from '@blog/common'
import { useMarkdownBindings } from './MarkdownRenderer'

const props = defineProps<{
  /** Markdown 源文本 */
  source: string
}>()

const html = computed(() => renderMarkdown(props.source))
const root = ref<HTMLElement | null>(null)

useMarkdownBindings(root, () => props.source)
</script>

<template>
  <div ref="root" class="markdown" v-html="html" />
</template>
