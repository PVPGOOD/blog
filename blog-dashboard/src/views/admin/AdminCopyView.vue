<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { ApiError, formatApiError } from '@/api/http'
import { fetchSiteProfile, profileBasics, updateSiteProfile, type PageCopy, type SiteProfileDto } from '@/api/site'
import { Icon } from '@blog/common/components'
import { renderMarkdown } from '@blog/common'

/**
 * 页面文案：前台各页面的标题 / 简介、说明类文字、每页文章数。
 *
 *   页面标题与简介 → 前台页面顶部 + 搜索引擎标题 / 描述（同一份，不会不一致）
 *   说明文字       → Markdown，后端安全渲染后在前台展示
 *
 * 与「首页与资料」共用站点资料接口和版本号；保存时带上其余字段原样提交。
 */

interface PageMeta { key: string; label: string; path?: string; hint?: string; seo: boolean }
interface BlockMeta { key: string; label: string; hint: string }

const PAGE_META: PageMeta[] = [
  { key: 'posts', label: '文章列表', path: '/posts', seo: true },
  { key: 'categories', label: '系列（分类）', path: '/categories', hint: '分类详情页标题为「标题：分类名」', seo: true },
  { key: 'tags', label: '标签', path: '/tags', hint: '标签详情页标题为「标题：#标签名」', seo: true },
  { key: 'archives', label: '归档', path: '/archives', hint: '简介可用 {count} 表示文章总数', seo: true },
  { key: 'guestbook', label: '留言板', path: '/guestbook', seo: true },
  { key: 'links', label: '友链', path: '/links', seo: true },
  { key: 'not-found', label: '404 页面', seo: true },
  { key: 'post-thanks', label: '文章末尾致谢', hint: '显示在每篇文章正文之后', seo: false },
  { key: 'maintenance', label: '维护页', hint: '后端不可用时前台显示', seo: false },
]

const BLOCK_META: BlockMeta[] = [
  { key: 'comment-guidelines', label: '评论区讨论准则', hint: '文章评论区点「讨论准则」展开' },
  { key: 'guestbook-guidelines', label: '留言板说明', hint: '留言板点「留言说明」展开' },
  { key: 'link-apply', label: '友链申请说明', hint: '友链页申请表单顶部' },
  { key: 'post-license', label: '文章版权协议', hint: '每篇文章末尾，© 年份与作者自动生成' },
  { key: 'maintenance-contact', label: '维护页联系说明', hint: '维护页社交链接上方' },
]

const SITE_URL = ((import.meta.env.VITE_SITE_URL as string | undefined) ?? 'https://blog.pvpgood.com').replace(/\/$/, '')

const loading = ref(true)
const loadError = ref('')
const saving = ref(false)
const saved = ref(false)
const error = ref('')

const profile = ref<SiteProfileDto | null>(null)
const pages = ref<Record<string, PageCopy>>({})
const blocks = ref<Record<string, string>>({})
const postsPerPage = ref(6)
const previewing = ref<Record<string, boolean>>({})

async function load() {
  loading.value = true
  loadError.value = ''
  try {
    const p = await fetchSiteProfile()
    profile.value = p
    pages.value = Object.fromEntries(p.pages.map((x) => [x.key, { ...x, seoDescription: x.seoDescription ?? '' }]))
    blocks.value = Object.fromEntries(p.blocks.map((b) => [b.key, b.contentMd]))
    postsPerPage.value = p.postsPerPage
  } catch (e) {
    loadError.value = formatApiError(e, '加载失败')
  } finally {
    loading.value = false
  }
}

onMounted(load)

const previewHtml = computed(() =>
  Object.fromEntries(Object.entries(blocks.value).map(([k, md]) => [k, md.trim() ? renderMarkdown(md) : ''])))

async function save() {
  if (saving.value || !profile.value) return
  error.value = ''
  const emptyTitle = PAGE_META.find((m) => !pages.value[m.key]?.title.trim())
  if (emptyTitle) { error.value = `「${emptyTitle.label}」的标题不能为空`; return }
  if (!Number.isInteger(postsPerPage.value) || postsPerPage.value < 1 || postsPerPage.value > 50) {
    error.value = '每页文章数需在 1-50 之间'
    return
  }

  saving.value = true
  try {
    const next = await updateSiteProfile({
      ...profileBasics(profile.value),
      pages: PAGE_META.map((m) => {
        const p = pages.value[m.key]!
        return { key: m.key, title: p.title.trim(), intro: p.intro.trim(), seoDescription: p.seoDescription?.trim() || null }
      }),
      blocks: BLOCK_META.map((m) => ({ key: m.key, contentMd: blocks.value[m.key] ?? '' })),
      postsPerPage: postsPerPage.value,
    }, profile.value.version)
    profile.value = next
    saved.value = true
    setTimeout(() => (saved.value = false), 1500)
  } catch (e) {
    error.value = e instanceof ApiError && e.status === 412
      ? '站点资料已在别处被修改（例如「首页与资料」页），请刷新后再保存'
      : formatApiError(e, '保存失败')
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <header class="head">
    <h1 class="title">页面文案</h1>
    <p class="muted">
      前台各页面顶部的标题与简介、说明类文字。页面标题与 SEO 描述也用于搜索引擎结果，前台和搜索引擎显示一致。
      可用占位符 <code>{site}</code>（站点名称）。
    </p>
  </header>

  <p v-if="loading" class="muted">加载中…</p>
  <p v-else-if="loadError" class="err">{{ loadError }} <button class="op" type="button" @click="load">重试</button></p>

  <form v-else class="form" @submit.prevent="save">
    <section class="card">
      <h2>列表</h2>
      <label class="field inline">
        <span>文章列表每页显示</span>
        <input v-model.number="postsPerPage" type="number" min="1" max="50" />
        <span class="dim">篇</span>
      </label>
    </section>

    <section class="card">
      <h2>页面标题与简介</h2>
      <div v-for="meta in PAGE_META" :key="meta.key" class="page-row">
        <div class="page-label">
          <strong>{{ meta.label }}</strong>
          <a v-if="meta.path" :href="SITE_URL + meta.path" target="_blank" rel="noopener" class="path">
            {{ meta.path }} <Icon name="external" :size="11" />
          </a>
          <small v-if="meta.hint" class="dim">{{ meta.hint }}</small>
        </div>
        <div v-if="pages[meta.key]" class="page-fields">
          <label class="field">
            <span>标题</span>
            <input v-model="pages[meta.key]!.title" maxlength="60" />
          </label>
          <label class="field">
            <span>简介</span>
            <textarea v-model="pages[meta.key]!.intro" rows="2" maxlength="300" placeholder="留空则不显示" />
          </label>
          <label v-if="meta.seo" class="field">
            <span>SEO 描述</span>
            <input v-model="pages[meta.key]!.seoDescription" maxlength="300" placeholder="留空则使用简介" />
          </label>
        </div>
      </div>
    </section>

    <section class="card">
      <h2>说明文字</h2>
      <p class="hint">支持 Markdown（列表、加粗、链接等），不支持 HTML。</p>
      <div v-for="meta in BLOCK_META" :key="meta.key" class="block">
        <div class="block-head">
          <div>
            <strong>{{ meta.label }}</strong>
            <small class="dim">{{ meta.hint }}</small>
          </div>
          <div class="tabs">
            <button type="button" class="tab" :class="{ active: !previewing[meta.key] }" @click="previewing[meta.key] = false">编辑</button>
            <button type="button" class="tab" :class="{ active: previewing[meta.key] }" @click="previewing[meta.key] = true">预览</button>
          </div>
        </div>
        <textarea v-if="!previewing[meta.key]" v-model="blocks[meta.key]" class="md" rows="6" maxlength="5000" spellcheck="false" />
        <div v-else class="md-preview" v-html="previewHtml[meta.key] || '<p class=&quot;dim&quot;>（空）</p>'" />
      </div>
    </section>

    <div class="actions">
      <p v-if="error" class="err">{{ error }}</p>
      <button class="btn-primary" type="submit" :disabled="saving">
        <Icon name="check" :size="13" />
        {{ saving ? '保存中…' : (saved ? '已保存' : '保存') }}
      </button>
    </div>
  </form>
</template>

<style scoped>
.title { margin: 0 0 0.3rem; }
.muted { font-family: var(--font-display); font-size: 0.85rem; color: var(--text-muted); margin: 0; }
.muted code { font-family: var(--font-code); font-size: 0.8rem; padding: 0.05em 0.35em; background: var(--code-bg); border: 1px solid var(--border); border-radius: 3px; color: var(--accent); }
.dim { color: var(--text-soft); font-size: 0.74rem; }
.err { margin: 0; }
.hint { margin: 0; font-size: 0.78rem; color: var(--text-muted); }

.form { display: flex; flex-direction: column; gap: 1rem; }
.card {
  border: 1px solid var(--border); border-radius: 8px; background: var(--bg-elev);
  padding: 1rem 1.1rem 1.1rem; display: flex; flex-direction: column; gap: 0.8rem;
}
.card h2 { font-family: var(--font-display); font-size: 1rem; margin: 0; }

.field { display: flex; flex-direction: column; gap: 0.25rem; min-width: 0; }
.field > span { font-family: var(--font-display); font-size: 0.7rem; letter-spacing: 0.04em; color: var(--text-soft); }
.field.inline { flex-direction: row; align-items: center; gap: 0.6rem; }
.field.inline > span:first-child { font-size: 0.85rem; color: var(--text); letter-spacing: 0; }
.field.inline input { width: 5rem; }
input, textarea {
  width: 100%; padding: 0.45rem 0.7rem;
  background: var(--bg-elev-strong); border: 1px solid var(--border); border-radius: 6px;
  color: var(--text); font: inherit; font-size: 0.88rem;
}
textarea { resize: vertical; }
input:focus, textarea:focus { outline: none; border-color: var(--accent); }

.page-row {
  display: grid; grid-template-columns: 11rem minmax(0, 1fr); gap: 0.9rem;
  padding: 0.8rem 0; border-top: 1px dashed var(--border);
}
.page-row:first-of-type { border-top: none; padding-top: 0; }
.page-label { display: flex; flex-direction: column; gap: 0.25rem; }
.page-label strong { font-family: var(--font-display); font-size: 0.88rem; }
.path { display: inline-flex; align-items: center; gap: 0.2rem; font-family: var(--font-code); font-size: 0.74rem; color: var(--accent); }
.page-fields { display: flex; flex-direction: column; gap: 0.5rem; }

.block { display: flex; flex-direction: column; gap: 0.4rem; padding-top: 0.8rem; border-top: 1px dashed var(--border); }
.block:first-of-type { border-top: none; padding-top: 0; }
.block-head { display: flex; justify-content: space-between; align-items: flex-end; gap: 0.6rem; flex-wrap: wrap; }
.block-head strong { font-family: var(--font-display); font-size: 0.88rem; margin-right: 0.5rem; }
.tabs { display: flex; border: 1px solid var(--border); border-radius: 6px; overflow: hidden; }
.tab { padding: 0.25rem 0.7rem; border: none; background: transparent; color: var(--text-muted); font-size: 0.76rem; cursor: pointer; }
.tab.active { background: var(--bg-elev-strong); color: var(--text); font-weight: 600; }
.md { font-family: var(--font-code); font-size: 0.85rem; line-height: 1.65; }
.md-preview {
  padding: 0.6rem 0.9rem; min-height: 6rem; border: 1px solid var(--border); border-radius: 6px;
  background: var(--bg-elev-strong); font-size: 0.86rem; line-height: 1.75; color: var(--text-muted);
}
.md-preview :deep(ul) { margin: 0.2rem 0; padding-left: 1.2rem; }
.md-preview :deep(p) { margin: 0 0 0.4rem; }
.actions { display: flex; justify-content: flex-end; align-items: center; gap: 0.9rem; position: sticky; bottom: 0; padding: 0.6rem 0; background: var(--bg); }

@media (max-width: 720px) {
  .page-row { grid-template-columns: 1fr; gap: 0.5rem; }
}
</style>
