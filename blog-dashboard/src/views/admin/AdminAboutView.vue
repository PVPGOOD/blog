<script setup lang="ts">
import { onMounted, ref, computed } from 'vue'
import { fetchAdminPage, upsertPage } from '@/api/content'
import { formatApiError } from '@/api/http'
import { Icon } from '@blog/common/components'
import { renderMarkdown } from '@blog/common'

/**
 * 单页面 markdown 编辑器。当前固定到 key="about"；将来如有多页可
 * 改成 select 选择 key。逻辑薄到不必抽 composable。
 */
const KEY = 'about'
const SITE_URL = ((import.meta.env.VITE_SITE_URL as string | undefined) ?? 'https://blog.pvpgood.com').replace(/\/$/, '')

const loading = ref(true)
const submitting = ref(false)
const error = ref('')
const successFlash = ref(false)

const form = ref({ title: '', contentMd: '' })
const updatedAt = ref<string>('')
const tab = ref<'write' | 'preview'>('write')

const previewHtml = computed(() =>
  form.value.contentMd ? renderMarkdown(form.value.contentMd) : ''
)

onMounted(async () => {
  try {
    const page = await fetchAdminPage(KEY)
    form.value.title = page.title || '关于'
    form.value.contentMd = page.contentMd
    updatedAt.value = page.updatedAt
  } catch (e) {
    error.value = formatApiError(e, '加载失败')
  } finally {
    loading.value = false
  }
})

async function save() {
  if (submitting.value) return
  if (!form.value.title.trim()) {
    error.value = '标题不能为空'
    return
  }
  if (!form.value.contentMd.trim()) {
    error.value = '正文不能为空'
    return
  }
  error.value = ''
  submitting.value = true
  try {
    const page = await upsertPage(KEY, {
      title: form.value.title.trim(),
      contentMd: form.value.contentMd,
    })
    updatedAt.value = page.updatedAt
    successFlash.value = true
    setTimeout(() => (successFlash.value = false), 1500)
  } catch (e) {
    error.value = formatApiError(e, '保存失败')
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <header class="head">
    <div class="title-row">
      <h1 class="title">关于页</h1>
      <a class="preview-link" :href="`${SITE_URL}/about`" target="_blank" rel="noopener">
        <Icon name="link" :size="13" />
        访问 /about
      </a>
    </div>
    <p class="muted">
      支持完整 Markdown，内容只对你可见编辑，公开发布到 <code>/about</code>。
      <span v-if="updatedAt" class="dim">· 上次更新 {{ updatedAt.slice(0, 16).replace('T', ' ') }}</span>
    </p>
  </header>

  <p v-if="loading" class="muted">加载中…</p>
  <p v-else-if="error" class="err">{{ error }}</p>

  <section v-else class="form">
    <div class="field">
      <label>页面标题</label>
      <input v-model="form.title" type="text" maxlength="200" />
    </div>

    <div class="editor">
      <div class="tabs">
        <button type="button" class="tab" :class="{ active: tab === 'write' }" @click="tab = 'write'">Write</button>
        <button type="button" class="tab" :class="{ active: tab === 'preview' }" @click="tab = 'preview'">Preview</button>
        <span class="info">{{ form.contentMd.length }} 字</span>
      </div>
      <textarea
        v-if="tab === 'write'"
        v-model="form.contentMd"
        class="md-editor"
        rows="22"
        spellcheck="false"
        placeholder="正文 Markdown..."
      />
      <div v-else class="md-preview markdown" v-html="previewHtml" />
    </div>

    <div class="actions">
      <button class="btn-primary" type="button" :disabled="submitting" @click="save">
        <Icon name="check" :size="13" />
        {{ submitting ? '保存中…' : (successFlash ? '已保存' : '保存') }}
      </button>
    </div>
  </section>
</template>

<style scoped>
.title-row { display: flex; align-items: center; justify-content: space-between; gap: 0.6rem; }
.title { margin: 0; }
.preview-link {
  display: inline-flex; align-items: center; gap: 0.3rem;
  font-size: 0.78rem; color: var(--text-muted);
  padding: 0.25rem 0.6rem; border: 1px dashed var(--border-strong); border-radius: 999px;
}
.preview-link:hover { color: var(--accent); border-color: var(--accent); border-style: solid; }
.muted { font-family: var(--font-display); font-size: 0.85rem; color: var(--text-muted); }
.muted code { font-family: var(--font-code); font-size: 0.8rem; padding: 0.05em 0.35em; background: var(--code-bg); border: 1px solid var(--border); border-radius: 3px; color: var(--accent); }
.dim { color: var(--text-soft); margin-left: 0.4rem; }

.form { display: flex; flex-direction: column; gap: 0.85rem; }
.field { display: flex; flex-direction: column; gap: 0.3rem; }
.field label {
  font-family: var(--font-display); font-size: 0.74rem; letter-spacing: 0.04em;
  color: var(--text-soft); text-transform: uppercase;
}

.editor {
  display: flex; flex-direction: column;
  background: var(--bg-elev-strong);
  border: 1px solid var(--border);
  border-radius: 6px;
  overflow: hidden;
}
.tabs { display: flex; align-items: center; background: var(--bg-soft); border-bottom: 1px solid var(--border); }
.tab {
  padding: 0.5rem 0.95rem; background: transparent; border: none; border-right: 1px solid var(--border);
  color: var(--text-muted); font-family: var(--font-display); font-size: 0.78rem;
  font-weight: 600; cursor: pointer;
}
.tab.active { color: var(--text); background: var(--bg-elev-strong); }
.info { margin-left: auto; padding: 0 0.85rem; font-size: 0.72rem; color: var(--text-soft); font-variant-numeric: tabular-nums; }
.md-editor {
  width: 100%; min-height: 460px; padding: 0.85rem 1rem;
  background: var(--bg-elev-strong); border: none; outline: none; resize: vertical;
  color: var(--text); font-family: var(--font-code); font-size: 0.92rem; line-height: 1.7;
}
/* 正文样式与线上相同（容器同时有 markdown 类），这里只管预览框 */
.md-preview {
  padding: 1rem 1.2rem;
  min-height: 460px;
}

.actions { display: flex; justify-content: flex-end; }
</style>
