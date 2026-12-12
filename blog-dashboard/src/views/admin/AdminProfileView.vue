<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { fetchAdminCategories } from '@/api/content'
import { ApiError, formatApiError } from '@/api/http'
import { SOCIAL_ICONS, fetchSiteProfile, fetchSiteSettings, profileBasics, updateSiteProfile, updateSiteSettings, type SiteProfileInput } from '@/api/site'
import { Icon } from '@blog/common/components'

/**
 * 首页与资料：前台展示的文案与链接。
 *
 *   站点名称 / 作者 / 描述 → 站点设置（与 SEO 页共用，保存时只在有改动时提交）
 *   其余字段              → 站点资料 /api/admin/site/profile
 *
 * 两者各自带版本号（If-Match），被别处改过会提示刷新。关于页正文在「关于页」编辑。
 */

const SITE_URL = (import.meta.env.VITE_SITE_URL as string | undefined) ?? 'https://blog.pvpgood.com'

const loading = ref(true)
const saving = ref(false)
const loadError = ref('')
const error = ref('')
const fieldErrors = ref<Record<string, string[]>>({})
const saved = ref(false)

const basics = ref({ siteTitle: '', authorName: '', siteDescription: '' })
const basicsOriginal = ref({ siteTitle: '', authorName: '', siteDescription: '' })
const settingsVersion = ref(0)

const form = ref<SiteProfileInput>({
  avatarUrl: null, heroTitle: '', heroSubtitle: '', socialLinks: [], seriesTitle: '', seriesSubtitle: '',
  series: [], aboutSubtitle: '', footerNote: null,
})
const profileVersion = ref(0)
const updatedAt = ref('')
const categories = ref<string[]>([])

const ICON_LABELS: Record<string, string> = {
  github: 'GitHub', twitter: 'Twitter / X', linkedin: 'LinkedIn', mail: '邮箱', rss: 'RSS', globe: '网站', link: '链接', message: '消息',
}

async function load() {
  loading.value = true
  loadError.value = ''
  try {
    const [profile, settings, cats] = await Promise.all([fetchSiteProfile(), fetchSiteSettings(), fetchAdminCategories().catch(() => [])])
    form.value = profileBasics(profile)
    profileVersion.value = profile.version
    updatedAt.value = profile.updatedAt
    basics.value = { siteTitle: settings.siteTitle, authorName: settings.authorName, siteDescription: settings.siteDescription }
    basicsOriginal.value = { ...basics.value }
    settingsVersion.value = settings.version
    categories.value = cats.map((c) => c.name)
  } catch (e) {
    loadError.value = formatApiError(e, '加载失败')
  } finally {
    loading.value = false
  }
}

onMounted(load)

/* ---------- 列表编辑 ---------- */

function move<T>(list: T[], index: number, delta: number) {
  const target = index + delta
  if (target < 0 || target >= list.length) return
  const [item] = list.splice(index, 1)
  list.splice(target, 0, item!)
}

const addSocial = () => form.value.socialLinks.push({ name: '', url: 'https://', icon: 'link' })
const addSeries = () => form.value.series.push({ category: '', name: '', description: '' })

/** 已有文章分类但还没放进系列的，方便一键加入 */
const unlistedCategories = computed(() => categories.value.filter((c) => !form.value.series.some((s) => s.category.trim() === c)))

function fieldError(path: string): string | undefined {
  return fieldErrors.value[path]?.[0]
}

/* ---------- 保存 ---------- */

const basicsChanged = computed(() =>
  basics.value.siteTitle !== basicsOriginal.value.siteTitle
  || basics.value.authorName !== basicsOriginal.value.authorName
  || basics.value.siteDescription !== basicsOriginal.value.siteDescription)

async function save() {
  if (saving.value) return
  error.value = ''
  fieldErrors.value = {}
  if (!basics.value.siteTitle.trim() || !basics.value.authorName.trim()) { error.value = '站点名称和作者不能为空'; return }

  saving.value = true
  try {
    const payload: SiteProfileInput = {
      ...form.value,
      heroTitle: form.value.heroTitle.trim(),
      heroSubtitle: form.value.heroSubtitle.trim(),
      avatarUrl: form.value.avatarUrl?.trim() || null,
      footerNote: form.value.footerNote?.trim() || null,
      socialLinks: form.value.socialLinks.filter((l) => l.name.trim() || l.url.trim().replace(/^https?:\/\/$/, '')),
      series: form.value.series.filter((s) => s.category.trim()).map((s) => ({ ...s, name: s.name.trim() || s.category.trim() })),
    }
    const profile = await updateSiteProfile(payload, profileVersion.value)
    profileVersion.value = profile.version
    updatedAt.value = profile.updatedAt

    if (basicsChanged.value) {
      const settings = await updateSiteSettings({ ...basics.value }, settingsVersion.value)
      settingsVersion.value = settings.version
      basicsOriginal.value = { ...basics.value }
    }

    saved.value = true
    setTimeout(() => (saved.value = false), 1500)
  } catch (e) {
    if (e instanceof ApiError && e.fieldErrors) fieldErrors.value = e.fieldErrors
    error.value = formatApiError(e, '保存失败')
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <header class="head">
    <div class="title-row">
      <h1 class="title">首页与资料</h1>
      <a class="preview-link" :href="SITE_URL" target="_blank" rel="noopener">
        <Icon name="external" :size="13" />
        访问前台
      </a>
    </div>
    <p class="muted">
      前台首页、页头页脚、关于页上显示的文字和链接。保存后刷新前台即可看到。
      <span v-if="updatedAt" class="dim">· 上次更新 {{ updatedAt.slice(0, 16).replace('T', ' ') }}</span>
    </p>
  </header>

  <p v-if="loading" class="muted">加载中…</p>
  <p v-else-if="loadError" class="err">{{ loadError }} <button class="op" type="button" @click="load">重试</button></p>

  <form v-else class="form" @submit.prevent="save">
    <!-- 基本信息 -->
    <section class="card">
      <h2>基本信息</h2>
      <p class="hint">显示在页头、页脚和浏览器标题上；站点描述也用于搜索引擎。</p>
      <div class="grid">
        <label class="field">
          <span>站点名称</span>
          <input v-model="basics.siteTitle" maxlength="120" placeholder="博客名称" />
        </label>
        <label class="field">
          <span>作者</span>
          <input v-model="basics.authorName" maxlength="80" />
        </label>
        <label class="field wide">
          <span>站点描述</span>
          <textarea v-model="basics.siteDescription" rows="2" maxlength="500" />
        </label>
        <label class="field">
          <span>头像地址</span>
          <input v-model="form.avatarUrl" maxlength="512" placeholder="/avatar.jpg 或 https://…" />
          <small v-if="fieldError('avatarUrl')" class="field-err">{{ fieldError('avatarUrl') }}</small>
        </label>
        <div class="avatar-preview">
          <img v-if="form.avatarUrl && /^(https?:\/\/)/.test(form.avatarUrl)" :src="form.avatarUrl" alt="" referrerpolicy="no-referrer" />
          <span v-else class="dim">站内路径的头像在前台显示</span>
        </div>
        <label class="field wide">
          <span>页脚附加文字</span>
          <input v-model="form.footerNote" maxlength="200" placeholder="Powered by Vue（留空则只显示 © 年份 作者）" />
        </label>
      </div>
    </section>

    <section v-if="form.commentsEnabled !== undefined && form.guestbookEnabled !== undefined" class="card">
      <h2>评论与留言</h2>
      <p class="hint">关闭后，访客不能查看或参与。已保存的评论和留言会保留，重新开启后恢复显示。</p>
      <div class="grid">
        <label class="discussion-option">
          <input v-model="form.commentsEnabled" type="checkbox" />
          启用文章评论区
        </label>
        <label class="discussion-option">
          <input v-model="form.guestbookEnabled" type="checkbox" />
          启用留言板
        </label>
      </div>
    </section>

    <!-- 首页标语 -->
    <section class="card">
      <h2>首页标语</h2>
      <p class="hint">大标题和副标题都留空时，首页会直接显示「最近文章」。</p>
      <div class="grid">
        <label class="field wide">
          <span>大标题</span>
          <input v-model="form.heroTitle" maxlength="120" placeholder="留空则不显示" />
          <small v-if="fieldError('heroTitle')" class="field-err">{{ fieldError('heroTitle') }}</small>
        </label>
        <label class="field wide">
          <span>副标题</span>
          <input v-model="form.heroSubtitle" maxlength="300" placeholder="留空则不显示" />
        </label>
      </div>
    </section>

    <!-- 社交链接 -->
    <section class="card">
      <div class="card-head">
        <h2>社交链接</h2>
        <button class="op" type="button" :disabled="form.socialLinks.length >= 12" @click="addSocial">+ 添加</button>
      </div>
      <p class="hint">显示在首页标语下方、关于页和页脚。地址支持 https:// 与 mailto:。</p>

      <p v-if="!form.socialLinks.length" class="empty">还没有社交链接。</p>
      <div v-for="(link, i) in form.socialLinks" :key="i" class="row">
        <span class="row-icon"><Icon :name="link.icon" :size="15" /></span>
        <select v-model="link.icon" class="select" aria-label="图标">
          <option v-for="icon in SOCIAL_ICONS" :key="icon" :value="icon">{{ ICON_LABELS[icon] }}</option>
        </select>
        <input v-model="link.name" class="grow-1" maxlength="40" placeholder="名称（鼠标悬停提示）" />
        <input v-model="link.url" class="grow-2" maxlength="512" placeholder="https://github.com/you" />
        <div class="row-ops">
          <button class="icon-op" type="button" title="上移" :disabled="i === 0" @click="move(form.socialLinks, i, -1)">↑</button>
          <button class="icon-op" type="button" title="下移" :disabled="i === form.socialLinks.length - 1" @click="move(form.socialLinks, i, 1)">↓</button>
          <button class="icon-op danger" type="button" title="删除" @click="form.socialLinks.splice(i, 1)"><Icon name="trash" :size="13" /></button>
        </div>
        <small v-if="fieldError(`socialLinks[${i}].name`) || fieldError(`socialLinks[${i}].url`)" class="field-err row-err">
          {{ fieldError(`socialLinks[${i}].name`) ?? fieldError(`socialLinks[${i}].url`) }}
        </small>
      </div>
    </section>

    <!-- 系列 -->
    <section class="card">
      <div class="card-head">
        <h2>系列</h2>
        <button class="op" type="button" :disabled="form.series.length >= 30" @click="addSeries">+ 添加</button>
      </div>
      <p class="hint">设置分类页和归档页的系列顺序。「分类」需与文章的分类名一致。</p>

      <datalist id="category-options">
        <option v-for="c in categories" :key="c" :value="c" />
      </datalist>

      <p v-if="!form.series.length" class="empty">还没有系列。</p>
      <div v-for="(item, i) in form.series" :key="i" class="row">
        <span class="row-index">{{ i + 1 }}</span>
        <input v-model="item.category" class="grow-1" list="category-options" maxlength="60" placeholder="分类" />
        <input v-model="item.name" class="grow-1" maxlength="60" :placeholder="item.category || '显示名（默认同分类）'" />
        <input v-model="item.description" class="grow-2" maxlength="200" placeholder="一句话介绍" />
        <div class="row-ops">
          <button class="icon-op" type="button" title="上移" :disabled="i === 0" @click="move(form.series, i, -1)">↑</button>
          <button class="icon-op" type="button" title="下移" :disabled="i === form.series.length - 1" @click="move(form.series, i, 1)">↓</button>
          <button class="icon-op danger" type="button" title="删除" @click="form.series.splice(i, 1)"><Icon name="trash" :size="13" /></button>
        </div>
        <small v-if="fieldError(`series[${i}].category`)" class="field-err row-err">{{ fieldError(`series[${i}].category`) }}</small>
      </div>

      <p v-if="unlistedCategories.length" class="hint">
        未加入系列的分类：
        <button
          v-for="c in unlistedCategories"
          :key="c"
          class="chip"
          type="button"
          @click="form.series.push({ category: c, name: c, description: '' })"
        >+ {{ c }}</button>
      </p>
    </section>

    <!-- 关于页 -->
    <section class="card">
      <h2>关于页</h2>
      <div class="grid">
        <label class="field wide">
          <span>副标题</span>
          <input v-model="form.aboutSubtitle" maxlength="200" placeholder="留空则不显示" />
        </label>
      </div>
      <p class="hint">关于页的标题和正文在 <RouterLink to="/admin/about">关于页</RouterLink> 编辑。</p>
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
.title-row { display: flex; align-items: center; justify-content: space-between; gap: 0.6rem; }
.title { margin: 0; }
.preview-link {
  display: inline-flex; align-items: center; gap: 0.3rem;
  font-size: 0.78rem; color: var(--text-muted);
  padding: 0.25rem 0.6rem; border: 1px dashed var(--border-strong); border-radius: 999px;
}
.preview-link:hover { color: var(--accent); border-color: var(--accent); border-style: solid; }
.muted { font-family: var(--font-display); font-size: 0.85rem; color: var(--text-muted); }
.dim { color: var(--text-soft); margin-left: 0.4rem; font-size: 0.78rem; }
.err { margin: 0; }

.form { display: flex; flex-direction: column; gap: 1rem; }
.card {
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--bg-elev);
  padding: 1rem 1.1rem 1.1rem;
  display: flex; flex-direction: column; gap: 0.7rem;
}
.card h2 { font-family: var(--font-display); font-size: 1rem; margin: 0; }
.card-head { display: flex; align-items: center; justify-content: space-between; gap: 0.6rem; }
.hint { margin: 0; font-size: 0.78rem; color: var(--text-muted); display: flex; flex-wrap: wrap; align-items: center; gap: 0.35rem; }
.hint a { color: var(--accent); }
.empty { margin: 0; font-size: 0.82rem; color: var(--text-soft); }

.grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 0.7rem 0.9rem; }
.field { display: flex; flex-direction: column; gap: 0.3rem; min-width: 0; }
.field.wide { grid-column: 1 / -1; }
.field > span {
  font-family: var(--font-display); font-size: 0.72rem; letter-spacing: 0.04em;
  color: var(--text-soft); text-transform: uppercase;
}
input:not([type='checkbox']), textarea, .select {
  width: 100%;
  padding: 0.5rem 0.7rem;
  background: var(--bg-elev-strong);
  border: 1px solid var(--border);
  border-radius: 6px;
  color: var(--text);
  font: inherit;
  font-size: 0.9rem;
  min-width: 0;
}
textarea { resize: vertical; }
input:not([type='checkbox']):focus, textarea:focus, .select:focus { outline: none; border-color: var(--accent); }
.field-err { color: var(--danger); font-size: 0.74rem; }

.discussion-option { display: flex; align-items: center; gap: 0.5rem; }
.discussion-option input { accent-color: var(--accent); }

.avatar-preview { display: flex; align-items: flex-end; min-height: 2.4rem; }
.avatar-preview img { width: 40px; height: 40px; border-radius: 50%; object-fit: cover; border: 1px solid var(--border); }

.row { display: flex; flex-wrap: wrap; align-items: center; gap: 0.5rem; }
.row .select { width: 8.5rem; flex: none; }
.row .grow-1 { flex: 1 1 8rem; width: auto; }
.row .grow-2 { flex: 2 1 12rem; width: auto; }
.row-icon, .row-index {
  width: 1.8rem; flex: none; display: inline-flex; justify-content: center;
  color: var(--text-muted); font-size: 0.78rem; font-variant-numeric: tabular-nums;
}
.row-ops { display: flex; gap: 0.25rem; flex: none; }
.row-err { flex-basis: 100%; padding-left: 2.3rem; }
.icon-op {
  width: 1.9rem; height: 1.9rem; display: inline-flex; align-items: center; justify-content: center;
  border: 1px solid var(--border); border-radius: 6px; background: transparent; color: var(--text-muted); cursor: pointer;
}
.icon-op:hover:not(:disabled) { color: var(--text); border-color: var(--border-strong); }
.icon-op.danger:hover:not(:disabled) { color: var(--danger); border-color: var(--danger); }
.icon-op:disabled { opacity: 0.35; cursor: default; }
.chip {
  padding: 0.25rem 0.65rem; border: 1px dashed var(--border-strong); border-radius: var(--radius, 6px);
  background: transparent; color: var(--text); cursor: pointer; font-size: 0.8rem;
}
.chip:hover { color: var(--accent); border-color: var(--accent); }
.chip { border-radius: 999px; font-size: 0.74rem; padding: 0.1rem 0.55rem; }

.actions { display: flex; justify-content: flex-end; align-items: center; gap: 0.9rem; position: sticky; bottom: 0; padding: 0.6rem 0; background: var(--bg); }

@media (max-width: 640px) {
  .grid { grid-template-columns: 1fr; }
  .row .select { width: 100%; flex: 1 1 100%; }
}
</style>
