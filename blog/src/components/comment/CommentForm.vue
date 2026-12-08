<script setup lang="ts">
import { Icon } from '@blog/common/components'
import { useCommentForm, type CommentFormProps, type SubmitPayload } from './CommentForm'

const props = withDefaults(defineProps<CommentFormProps>(), {
  variant: 'floor',
  placeholder: 'Type your comment here...',
  submitLabel: '发表评论',
  showCancel: false,
  autofocus: false,
  initialAuthor: '',
  initialEmail: '',
  initialWebsite: '',
  prefill: '',
  currentUser: null,
  submitting: false,
})

const emit = defineEmits<{
  submit: [payload: SubmitPayload]
  cancel: []
}>()

const {
  form, errors, isLoggedIn,
  tab, previewHtml, textarea, tools,
  onSubmit, onKeydown,
} = useCommentForm(props as Parameters<typeof useCommentForm>[0], (evt, payload) => {
  if (evt === 'submit' && payload) emit('submit', payload)
  else if (evt === 'cancel') emit('cancel')
})
</script>

<template>
  <form class="comment-form" :class="['variant-' + variant]" @submit.prevent="onSubmit">
    <!-- 已登录：紧凑身份条；未登录：填昵称邮箱网站 -->
    <div v-if="isLoggedIn && currentUser" class="identity-bar">
      <div class="identity-left">
        <span class="logged-dot" />
        <span class="logged-as">以</span>
        <strong class="logged-name">{{ currentUser.username }}</strong>
        <span v-if="currentUser.role === 'admin'" class="logged-badge">站长</span>
        <span class="logged-as">身份发布</span>
      </div>
    </div>
    <div v-else class="row identity">
      <div class="field">
        <input
          v-model="form.author"
          type="text"
          placeholder="昵称 *"
          autocomplete="nickname"
          :class="{ invalid: errors.author }"
        />
        <span v-if="errors.author" class="err">{{ errors.author }}</span>
      </div>
      <div class="field">
        <input
          v-model="form.email"
          type="email"
          placeholder="邮箱（可选 · 用于回复提醒）"
          autocomplete="email"
          :class="{ invalid: errors.email }"
        />
        <span v-if="errors.email" class="err">{{ errors.email }}</span>
      </div>
      <div class="field">
        <input
          v-model="form.website"
          type="url"
          placeholder="网站（可选）"
          autocomplete="url"
        />
      </div>
    </div>

    <!-- 编辑区：Tabs + 工具栏 + 内容 -->
    <div class="editor" :class="{ invalid: errors.content }">
      <div class="editor-head">
        <div class="tabs">
          <button
            type="button"
            class="tab"
            :class="{ active: tab === 'write' }"
            @click="tab = 'write'"
          >Write</button>
          <button
            type="button"
            class="tab"
            :class="{ active: tab === 'preview' }"
            @click="tab = 'preview'"
          >Preview</button>
        </div>
        <div class="toolbar" :class="{ disabled: tab === 'preview' }">
          <button
            v-for="t in tools"
            :key="t.key"
            type="button"
            class="tool-btn"
            :title="t.title"
            :aria-label="t.title"
            tabindex="-1"
            @click="t.action"
          >
            <span v-if="t.icon === 'h'">H</span>
            <span v-else-if="t.icon === 'b'" class="bold">B</span>
            <span v-else-if="t.icon === 'i'" class="italic">I</span>
            <span v-else-if="t.icon === 'quote'">"</span>
            <span v-else-if="t.icon === 'code'">{ }</span>
            <Icon v-else-if="t.icon === 'link'" name="link" :size="13" />
            <span v-else-if="t.icon === 'list-ul'">≡</span>
            <span v-else-if="t.icon === 'list-ol'">1.</span>
          </button>
        </div>
      </div>

      <div class="editor-body">
        <textarea
          v-show="tab === 'write'"
          ref="textarea"
          v-model="form.content"
          :placeholder="placeholder"
          :autofocus="autofocus"
          rows="6"
          @keydown="onKeydown"
        />
        <div
          v-if="tab === 'preview'"
          class="preview"
          :class="{ empty: !previewHtml }"
        >
          <div v-if="previewHtml" v-html="previewHtml" />
          <div v-else class="preview-empty">还没有内容可预览。</div>
        </div>
      </div>

      <div class="editor-foot">
        <span class="hint">
          完整 Markdown 支持 · <kbd>Ctrl/⌘ + Enter</kbd> 提交
        </span>
        <span class="counter" :class="{ warn: form.content.length > 800 }">
          {{ form.content.length }}
        </span>
      </div>

      <span v-if="errors.content" class="err err-block">{{ errors.content }}</span>
    </div>

    <div class="actions">
      <button v-if="showCancel" type="button" class="btn-ghost" @click="emit('cancel')">
        取消
      </button>
      <button type="submit" class="btn-primary" :disabled="submitting">
        <Icon name="arrow-right" :size="13" />
        <span>{{ submitting ? '提交中…' : submitLabel }}</span>
      </button>
    </div>
  </form>
</template>

<style scoped src="./CommentForm.css"></style>
