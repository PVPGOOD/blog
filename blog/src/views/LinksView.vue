<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import {
  applyLink as apiApplyLink,
  fetchLinksDirectory,
  formatApiError,
  friendLinkRel,
  type ApiLink,
  type LinkGroupDto,
} from '@/api/client'
import { Icon } from '@blog/common/components'
import { avatarHue, avatarLetter } from '@blog/common'
import { useSeo } from '@/composables/useSeo'
import { blockHtml, pageText } from '@/site/profile'
import { safeUrl, safeImageSrc } from '@blog/common'

/* ============ 数据 ============ */

const links = ref<ApiLink[]>([])
const groups = ref<LinkGroupDto[]>([])
/** 申请入口是否展示：只听后端的；目录加载完成之前一律不展示，避免先闪出表单 */
const applyEnabled = ref(false)
const loading = ref(true)
const error = ref('')

async function loadAll() {
  loading.value = true
  error.value = ''
  try {
    const directory = await fetchLinksDirectory()
    links.value = directory.links
    groups.value = directory.groups
    applyEnabled.value = directory.applyEnabled
  } catch (e) {
    error.value = formatApiError(e, '加载失败')
  } finally {
    loading.value = false
  }
}
onMounted(loadAll)

/** 把友链按 groupId 拆到对应分组下；未分组（含旧的 group 字符串）单独一组 */
const sectioned = computed(() => {
  const sections: Array<{ key: string; group: LinkGroupDto | null; items: ApiLink[] }> = []
  for (const g of groups.value) {
    sections.push({
      key: g.id,
      group: g,
      items: links.value.filter((l) => l.groupId === g.id),
    })
  }
  const ungrouped = links.value.filter((l) => !l.groupId)
  if (ungrouped.length) {
    sections.push({ key: '__ungrouped__', group: null, items: ungrouped })
  }
  // 不显示空分组（公开页友好）
  return sections.filter((s) => s.items.length > 0)
})

function host(url: string): string {
  try { return new URL(url).hostname.replace(/^www\./, '') } catch { return url }
}

useSeo(() => ({
  title: pageText('links').title,
  description: pageText('links').seoDescription ?? pageText('links').intro,
}))

/* ============ 申请友链表单 ============ */

const formOpen = ref(false)
const submitting = ref(false)
const submitError = ref('')
const submitSuccess = ref(false)

const form = reactive({
  name: '',
  url: '',
  description: '',
  avatarUrl: '',
  contactEmail: '',
  message: '',
})

/** LOGO 加载失败时回退到首字母头像 */
const brokenLogo = reactive<Record<string, boolean>>({})

function resetForm() {
  Object.assign(form, {
    name: '', url: '', description: '', avatarUrl: '',
    contactEmail: '', message: '',
  })
  submitError.value = ''
  submitSuccess.value = false
}

async function submitApply() {
  if (submitting.value) return
  submitError.value = ''
  if (!form.name.trim()) { submitError.value = '请填写站点名称'; return }
  if (!/^https?:\/\//i.test(form.url.trim())) { submitError.value = 'URL 必须以 http(s) 开头'; return }
  if (form.contactEmail && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(form.contactEmail)) {
    submitError.value = '邮箱格式不正确'; return
  }

  submitting.value = true
  try {
    await apiApplyLink({
      name: form.name.trim(),
      url: form.url.trim(),
      description: form.description.trim() || undefined,
      avatarUrl: form.avatarUrl.trim() || undefined,
      contactEmail: form.contactEmail.trim() || undefined,
      message: form.message.trim() || undefined,
    })
    submitSuccess.value = true
    resetFormPreserveSuccess()
  } catch (e) {
    submitError.value = formatApiError(e, '提交失败')
  } finally {
    submitting.value = false
  }
}

function resetFormPreserveSuccess() {
  Object.assign(form, {
    name: '', url: '', description: '', avatarUrl: '',
    contactEmail: '', message: '',
  })
  // submitSuccess 保留显示
}
</script>

<template>
  <div class="links-shell">
    <section class="head fade-up">
      <span class="page-label">LINKS</span>
      <h1 class="title">{{ pageText('links').title }}</h1>
      <p v-if="pageText('links').intro" class="muted">{{ pageText('links').intro }}</p>
    </section>

    <section class="links-page">
    <p v-if="loading" class="status">加载中…</p>
    <p v-else-if="error" class="status err">{{ error }}</p>

    <!-- 空状态：完全没数据 -->
    <div v-else-if="!sectioned.length" class="empty">
      <Icon name="link" :size="22" />
      <span class="empty-title">暂无友链</span>
      <span class="empty-sub">虚位以待，欢迎在下方申请</span>
    </div>

    <!-- 分组列表 -->
    <template v-else>
      <div v-for="sec in sectioned" :key="sec.key" class="group">
        <header class="group-head">
          <div class="group-meta">
            <h2>
              {{ sec.group?.name ?? '其他' }}
              <span class="count">{{ sec.items.length }}</span>
            </h2>
            <p v-if="sec.group?.description" class="group-desc">{{ sec.group.description }}</p>
          </div>
        </header>

        <div class="card-grid">
          <a
            v-for="l in sec.items"
            :key="l.id"
            class="link-card glass"
            :href="safeUrl(l.url)"
            target="_blank"
            :rel="friendLinkRel(l.rel)"
          >
            <img decoding="async"
                v-if="l.avatarUrl && !brokenLogo[l.id]"
                class="logo"
                :src="safeImageSrc(l.avatarUrl)"
                :alt="l.name"
                loading="lazy"
                @error="brokenLogo[l.id] = true"
              />
              <div
                v-else
                class="logo logo-letter"
                :style="{ background: `hsl(${avatarHue(l.name)} 65% 52%)` }"
              >
                {{ avatarLetter(l.name) }}
              </div>
              <div class="card-meta">
                <h3 class="link-name">{{ l.name }}</h3>
                <p class="link-desc">{{ l.description || host(l.url) }}</p>
              </div>
              <Icon class="external" name="external" :size="13" />
          </a>
        </div>
      </div>
    </template>

    <!-- ============ 申请友链（在线表单） ============ -->
    <section v-if="applyEnabled" class="apply">
      <header class="apply-head">
        <div>
          <h2>申请友链</h2>
          <p class="apply-sub">欢迎交换友链，提交后站长审核通过即会展示在这里。</p>
        </div>
        <button class="toggle" type="button" :aria-expanded="formOpen" @click="formOpen = !formOpen">
          <Icon :name="formOpen ? 'close' : 'link'" :size="13" />
          {{ formOpen ? '收起' : '我也要申请' }}
        </button>
      </header>

      <Transition name="fade">
        <form v-if="formOpen" class="apply-form" @submit.prevent="submitApply">
          <div v-if="blockHtml('link-apply')" class="apply-tip rich-text" v-html="blockHtml('link-apply')" />

          <Transition name="fade">
            <div v-if="submitSuccess" class="apply-success">
              <Icon name="check" :size="13" />
              提交成功，等待审核。
            </div>
          </Transition>

          <div class="grid2">
            <label class="field">
              <span>站点名称 *</span>
              <input v-model="form.name" type="text" maxlength="80" required />
            </label>
            <label class="field">
              <span>站点 URL *</span>
              <input v-model="form.url" type="url" placeholder="https://" maxlength="512" required />
            </label>
          </div>

          <label class="field">
            <span>站点描述（一句话）</span>
            <input v-model="form.description" type="text" maxlength="500" placeholder="比如：一个写工程随笔的博客" />
          </label>

          <label class="field">
            <span>站点 Logo / 头像 URL（可选）</span>
            <input v-model="form.avatarUrl" type="url" placeholder="留空将自动获取你网站的图标" maxlength="512" />
          </label>

          <div class="grid2">
            <label class="field">
              <span>联系邮箱（可选，仅站长可见）</span>
              <input v-model="form.contactEmail" type="email" maxlength="254" placeholder="方便站长联系你" />
            </label>
            <label class="field">
              <span>留言（可选）</span>
              <input v-model="form.message" type="text" maxlength="1000" placeholder="想说的话" />
            </label>
          </div>

          <p v-if="submitError" class="apply-err">{{ submitError }}</p>

          <footer class="apply-foot">
            <button type="button" class="btn-ghost" :disabled="submitting" @click="resetForm">清空</button>
            <button type="submit" class="btn-primary" :disabled="submitting">
              <Icon name="check" :size="13" />
              {{ submitting ? '提交中…' : '提交申请' }}
            </button>
          </footer>
        </form>
      </Transition>
    </section>
    </section>
  </div>
</template>

<style scoped>
.links-shell {
  width: min(100%, 960px);
  margin: 0 auto;
  padding: 2.4rem 0 3.5rem;
  font-family: var(--font-display);
}

/* ============== 页头 ============== */
.head { max-width: 680px; padding: 1.8rem 0 2.4rem; }
.page-label {
  color: var(--accent);
  font-family: var(--font-code);
  font-size: 0.65rem;
  font-weight: 700;
  letter-spacing: 0.14em;
}
.title {
  margin: 0.3rem 0 0.65rem;
  font-family: var(--font-display);
  font-size: clamp(1.8rem, 4vw, 2.5rem);
  letter-spacing: -0.035em;
  line-height: 1.2;
}
.head .muted { margin: 0; font-size: 0.92rem; line-height: 1.75; }

.links-page { display: flex; flex-direction: column; gap: 2.4rem; }
.status { color: var(--text-muted); margin: 0; }
.status.err { color: var(--danger); }

/* ============== 空状态 ============== */
.empty {
  display: flex; flex-direction: column; align-items: center; justify-content: center;
  gap: 0.4rem;
  padding: 3rem 1rem 2.5rem;
  border: 1px dashed var(--border-strong);
  border-radius: var(--radius-lg);
  color: var(--text-soft);
}
.empty-title { font-size: 0.96rem; color: var(--text); font-weight: 700; margin-top: 0.25rem; }
.empty-sub { font-size: 0.82rem; }

/* ============== 分组 ============== */
.group { display: flex; flex-direction: column; gap: 0.9rem; }
.group-head { display: flex; align-items: baseline; }
.group-meta { display: flex; flex-direction: column; gap: 0.2rem; min-width: 0; }
.group-meta h2 {
  margin: 0;
  display: inline-flex; align-items: baseline; gap: 0.45rem;
  font-size: 1rem; font-weight: 600; color: var(--text);
}
.count { font-size: 0.72rem; font-weight: 500; color: var(--text-soft); font-variant-numeric: tabular-nums; }
.group-desc { margin: 0; font-size: 0.8rem; line-height: 1.6; color: var(--text-soft); }

/* ============== 友链卡片 ============== */
.card-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(270px, 1fr));
  gap: 0.75rem;
}
.link-card {
  position: relative;
  display: flex; align-items: center; gap: 0.85rem;
  min-height: 76px;
  padding: 0.85rem 2.2rem 0.85rem 0.9rem;
  background: var(--bg-elev-strong);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  color: var(--text);
  text-decoration: none;
  transition: border-color var(--transition), background var(--transition), transform var(--transition);
}
.link-card:hover {
  border-color: var(--accent);
  background: color-mix(in srgb, var(--accent) 6%, var(--bg-elev-strong));
  transform: translateY(-1px);
}
.link-card:focus-visible { outline: 2px solid var(--accent); outline-offset: 2px; }

.logo {
  flex-shrink: 0;
  width: 44px; height: 44px;
  border-radius: 12px;
  object-fit: cover;
  background: var(--bg-soft);
  border: 1px solid var(--border);
}
.logo-letter {
  display: inline-flex; align-items: center; justify-content: center;
  font-weight: 700; font-size: 1.1rem;
  color: #fff;
  border: none;
}
.card-meta { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 0.2rem; }
.link-name {
  margin: 0;
  font-size: 0.93rem; font-weight: 600; letter-spacing: -0.01em;
  white-space: nowrap; overflow: hidden; text-overflow: ellipsis;
  transition: color var(--transition);
}
.link-desc {
  margin: 0;
  font-family: var(--font-body);
  font-size: 0.78rem; line-height: 1.5;
  color: var(--text-soft);
  display: -webkit-box;
  -webkit-line-clamp: 2;
  -webkit-box-orient: vertical;
  overflow: hidden;
}
.external {
  position: absolute; top: 0.8rem; right: 0.8rem;
  color: var(--text-soft);
  opacity: 0;
  transition: opacity var(--transition), color var(--transition);
}
.link-card:hover .link-name,
.link-card:hover .external { color: var(--accent); }
.link-card:hover .external,
.link-card:focus-visible .external { opacity: 1; }

/* ============== 申请友链 ============== */
.apply {
  display: flex; flex-direction: column; gap: 1rem;
  padding: 1.1rem 1.2rem;
  border: 1px dashed var(--border-strong);
  border-radius: var(--radius-lg);
}
.apply-head { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 0.8rem; }
.apply-head h2 { margin: 0; font-size: 0.98rem; font-weight: 600; color: var(--text); }
.apply-sub { margin: 0.2rem 0 0; font-size: 0.8rem; color: var(--text-soft); }
.toggle {
  display: inline-flex; align-items: center; gap: 0.35rem;
  padding: 0.42rem 1rem;
  background: var(--accent-soft);
  border: 1px solid transparent;
  border-radius: 999px;
  color: var(--accent);
  font-family: var(--font-display);
  font-size: 0.82rem; font-weight: 600;
  cursor: pointer;
  transition: background var(--transition), border-color var(--transition);
}
.toggle:hover { border-color: var(--accent); }

.apply-form {
  display: flex; flex-direction: column; gap: 0.8rem;
  padding-top: 1rem;
  border-top: 1px solid var(--border);
}
.apply-tip { margin: 0; font-size: 0.82rem; color: var(--text-muted); line-height: 1.65; }
.apply-tip :deep(p) { margin: 0 0 0.35rem; }
.apply-tip :deep(ul) { margin: 0; padding-left: 1.2rem; }
.apply-tip :deep(li)::marker { color: var(--accent); }
.apply-success {
  align-self: flex-start;
  display: inline-flex; align-items: center; gap: 0.4rem;
  padding: 0.45rem 0.85rem;
  background: var(--accent-soft); color: var(--accent);
  border: 1px solid var(--accent);
  border-radius: 8px;
  font-size: 0.85rem; font-weight: 600;
}
.apply-err { margin: 0; color: var(--danger); font-size: 0.82rem; }
.grid2 { display: grid; grid-template-columns: 1fr 1fr; gap: 0.8rem; }
.field { display: flex; flex-direction: column; gap: 0.3rem; }
.field span { font-size: 0.74rem; letter-spacing: 0.02em; color: var(--text-soft); }
.field input {
  min-height: 42px;
  padding: 0.5rem 0.75rem;
  background: var(--bg-elev-strong);
  border: 1px solid var(--border);
  border-radius: 10px;
  color: var(--text);
  font-family: var(--font-display);
  font-size: 0.92rem;
}
.field input:focus { outline: none; border-color: var(--accent); }

.apply-foot { display: flex; justify-content: flex-end; gap: 0.5rem; }
.btn-primary, .btn-ghost {
  display: inline-flex; align-items: center; gap: 0.35rem;
  padding: 0.45rem 1.1rem; border-radius: 999px;
  font-family: var(--font-display);
  font-size: 0.84rem; font-weight: 600;
  cursor: pointer; transition: all var(--transition);
}
.btn-primary { background: var(--accent); border: 1px solid var(--accent); color: var(--on-accent); }
.btn-primary:hover { background: var(--accent-hover); }
.btn-primary:disabled { opacity: 0.55; cursor: not-allowed; }
.btn-ghost { background: transparent; border: 1px solid var(--border-strong); color: var(--text-muted); }
.btn-ghost:hover { color: var(--accent); border-color: var(--accent); }

.fade-enter-active, .fade-leave-active { transition: opacity 220ms ease; }
.fade-enter-from, .fade-leave-to { opacity: 0; }

@media (max-width: 640px) {
  .links-shell { padding-top: 0.5rem; }
  .head { padding: 1.6rem 0 2rem; }
  .card-grid { grid-template-columns: 1fr; }
  .grid2 { grid-template-columns: 1fr; }
  .apply { padding: 1rem; }
}
</style>
