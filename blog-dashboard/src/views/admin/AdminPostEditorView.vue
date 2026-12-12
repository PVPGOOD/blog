<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { onBeforeRouteLeave, onBeforeRouteUpdate, useRoute, useRouter } from 'vue-router'
import { Icon } from '@blog/common/components'
import {
  createDraftBranch, deleteDraftBranch, discardEmptyDraft, fetchArticleDraft, fetchDraftBranches, fetchPublishedDraft,
  previewArticleDraft, previewSavedDraft, publishArticleDraft, saveArticleDraft, type ArticleDraft,
} from '@/api/content'
import { ApiError, formatApiError } from '@/api/http'
import { useAuth } from '@/composables/useAuth'
import { openPostPreview } from './openPostPreview'
import AdminDraftDialog from './AdminDraftDialog.vue'
import AdminMarkdownEditor from './AdminMarkdownEditor.vue'

const route = useRoute()
const router = useRouter()
const { state: auth } = useAuth()
const siteUrl = import.meta.env.VITE_SITE_URL || ''
const id = computed(() => String(route.params.id))
const draft = ref<ArticleDraft>()
const latest = ref<ArticleDraft>()
const markdown = ref('')
const busy = ref('')
const uploading = ref(false)
const error = ref('')
const notice = ref('')
const publishedRevision = ref('')
const branches = ref<string[]>([])
const dialogKind = ref<'history' | 'diff'>()
const createDialog = ref<HTMLDialogElement>()
const leaveDialog = ref<HTMLDialogElement>()
const newBranch = ref('')
const createError = ref('')
const temporary = new Map<string, string>()
type LeaveChoice = 'save' | 'discard' | 'stay'
let resolveLeave: ((choice: LeaveChoice) => void) | undefined
const branchLabel = (name: string) => name || '旧草稿'
const namedBranches = computed(() => branches.value.filter(Boolean))
const normalizeNewlines = (text: string) => text.replace(/\r\n?/g, '\n')
const dirty = computed(() => !!draft.value && markdown.value !== normalizeNewlines(draft.value.markdown))
const hasPublishPermission = computed(() => auth.user?.permissions.includes('posts.publish'))
const canPublish = computed(() => hasPublishPermission.value && draft.value?.canPublish &&
  draft.value.hasDraft && draft.value.hasChanges && !draft.value.conflict && !dirty.value && !latest.value && !publishedRevision.value)
const blocked = computed(() => !!busy.value || uploading.value || !!publishedRevision.value)
const cleanupKey = () => `editor-discarded:${id.value}`

function accept(next: ArticleDraft, keepText = false) {
  draft.value = next
  latest.value = undefined
  if (!keepText) markdown.value = normalizeNewlines(next.markdown)
}

function selectDraft(branch: ArticleDraft) {
  accept(branch)
  void router.replace({ query: branch.hasDraft ? { draft: branch.draftBranch || '__legacy' } : {} })
}

function acceptNewBranch(branch: ArticleDraft) {
  temporary.set(branch.draftBranch, branch.revision)
  branches.value = [...new Set([...branches.value, branch.draftBranch])].sort()
  selectDraft(branch)
}

async function cleanupEmpty(previous: ArticleDraft | undefined, keepalive = false) {
  if (!previous?.draftBranch || temporary.get(previous.draftBranch) !== previous.revision) return
  temporary.delete(previous.draftBranch)
  try {
    await discardEmptyDraft(id.value, previous.draftBranch, previous.revision, keepalive)
    branches.value = branches.value.filter(name => name !== previous.draftBranch)
  } catch {
    // 另一处已有保存或服务暂时不可用时，保留草稿。
  }
}

function sourceText() {
  if (!dirty.value) return draft.value?.markdown ?? ''
  const saved = draft.value?.markdown ?? ''
  return saved.includes('\r\n') && !saved.replaceAll('\r\n', '').includes('\n')
    ? markdown.value.replaceAll('\n', '\r\n')
    : markdown.value
}

async function load() {
  const postId = id.value
  busy.value = '正在加载…'
  draft.value = latest.value = undefined
  temporary.clear()
  branches.value = []
  createDialog.value?.close()
  dialogKind.value = undefined
  error.value = notice.value = publishedRevision.value = ''
  try {
    const start = route.query.start === '1'
    let selected = typeof route.query.draft === 'string' ? route.query.draft : ''
    if (selected && sessionStorage.getItem(cleanupKey()) === selected) {
      sessionStorage.removeItem(cleanupKey())
      selected = ''
    }
    const name = `draft-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 8)}`
    let next: ArticleDraft
    try {
      if (start) next = await createDraftBranch(postId, name)
      else if (selected) next = await fetchArticleDraft(postId, selected === '__legacy' ? '' : selected)
      else next = await fetchPublishedDraft(postId, true)
    } catch (e) {
      if (start || !selected || !(e instanceof ApiError) || e.status !== 404) throw e
      next = await fetchPublishedDraft(postId)
    }
    if (postId !== id.value) return
    if (start) acceptNewBranch(next)
    else selectDraft(next)
    const names = await fetchDraftBranches(postId)
    if (postId === id.value) branches.value = names
  } catch (e) {
    if (postId === id.value) error.value = formatApiError(e, '无法加载文章')
  } finally {
    if (postId === id.value) busy.value = ''
  }
}

async function switchBranch(event: Event) {
  const select = event.target as HTMLSelectElement
  const target = select.value
  const current = draft.value
  if (!current) return
  select.value = current.hasDraft ? current.draftBranch : '__none'
  if (!await permitLeave()) return
  busy.value = '正在切换…'
  error.value = notice.value = ''
  try {
    selectDraft(await fetchArticleDraft(id.value, target, false))
    await cleanupEmpty(current)
  } catch (e) {
    error.value = formatApiError(e, '无法切换草稿')
  } finally {
    busy.value = ''
  }
}

async function viewPublished() {
  const current = draft.value
  if (!current?.hasDraft || !await permitLeave()) return
  busy.value = '正在打开仓库版本…'
  error.value = notice.value = ''
  try {
    selectDraft(await fetchPublishedDraft(id.value))
    await cleanupEmpty(current)
  } catch (e) {
    error.value = formatApiError(e, '无法打开仓库版本')
  } finally {
    busy.value = ''
  }
}

function openCreate() {
  newBranch.value = createError.value = ''
  createDialog.value?.showModal()
}

async function createBranch() {
  const current = draft.value
  if (!current || !await permitLeave()) return
  busy.value = '正在创建…'
  createError.value = error.value = notice.value = ''
  try {
    acceptNewBranch(await createDraftBranch(id.value, newBranch.value.trim(), draft.value?.upstreamRevision))
    createDialog.value?.close()
    await cleanupEmpty(current)
    notice.value = '草稿分支已创建。'
  } catch (e) {
    createError.value = formatApiError(e, '无法创建草稿')
    if (e instanceof ApiError && e.status === 412) await refreshAfterConflict()
  } finally {
    busy.value = ''
  }
}

async function removeBranch() {
  const current = draft.value
  if (!current?.hasDraft || blocked.value || !window.confirm(
    `删除「${branchLabel(current.draftBranch)}」及其草稿提交？${dirty.value ? '未保存的编辑也会丢失。' : ''}`,
  )) return
  busy.value = '正在删除…'
  error.value = notice.value = ''
  try {
    await deleteDraftBranch(id.value, current.draftBranch, current.revision)
    temporary.delete(current.draftBranch)
    branches.value = branches.value.filter(name => name !== current.draftBranch)
    draft.value = latest.value = undefined
    notice.value = '草稿分支已删除。'
    selectDraft(await fetchPublishedDraft(id.value))
  } catch (e) {
    error.value = formatApiError(e, '无法删除草稿')
    if (e instanceof ApiError && e.status === 412) await refreshAfterConflict()
  } finally {
    busy.value = ''
  }
}

async function refreshAfterConflict() {
  try {
    const current = draft.value
    const next = current?.hasDraft ? await fetchArticleDraft(id.value, current.draftBranch) : await fetchPublishedDraft(id.value, true)
    if (!current?.hasDraft || next.revision === current.revision) {
      accept(next, true)
    } else {
      latest.value = next
      error.value = '草稿版本已变化。请先对照最新版本；编辑区里的文字仍然保留。'
    }
  } catch (e) {
    error.value += `；读取最新版本失败：${formatApiError(e)}`
  }
}

async function save(resolve = false) {
  const current = draft.value
  if (!current?.hasDraft || busy.value || uploading.value || latest.value || (!dirty.value && !resolve)) return false
  busy.value = '正在保存…'
  error.value = notice.value = ''
  try {
    const next = await saveArticleDraft(id.value, current.draftBranch, current.revision, sourceText(),
      resolve ? current.upstreamRevision : undefined)
    if (next.revision !== current.revision) temporary.delete(current.draftBranch)
    accept(next)
    notice.value = resolve ? '冲突已解决，草稿已保存。' : '草稿已保存。'
    return true
  } catch (e) {
    error.value = formatApiError(e, '保存失败')
    if (e instanceof ApiError && e.status === 412) await refreshAfterConflict()
    return false
  } finally {
    busy.value = ''
  }
}

function preview() {
  const postId = id.value
  const text = sourceText()
  error.value = openPostPreview(siteUrl, () => previewArticleDraft(postId, text)) ?? ''
}

function previewCommit(revision: string) {
  const current = draft.value
  if (!current || blocked.value) return
  const postId = id.value
  error.value = openPostPreview(siteUrl, () => previewSavedDraft(postId, current.draftBranch, revision)) ?? ''
}

async function publish() {
  const current = draft.value
  if (!current || !canPublish.value || blocked.value) return
  if (!window.confirm(`将「${branchLabel(current.draftBranch)}」压缩为一个提交，正式发布到 ${current.branch}？`)) return
  busy.value = '正在发布…'
  error.value = notice.value = ''
  try {
    const result = await publishArticleDraft(id.value, current.draftBranch, current.revision)
    publishedRevision.value = result.commit
    branches.value = branches.value.filter(name => name !== current.draftBranch)
    notice.value = result.synced ? '正式发布完成。' : '已正式发布，等待博客同步。'
    try {
      selectDraft(await fetchPublishedDraft(id.value, true))
      publishedRevision.value = ''
    } catch (e) {
      error.value = formatApiError(e, '无法重新加载文章')
    }
  } catch (e) {
    error.value = formatApiError(e, '发布失败')
    if (e instanceof ApiError && (e.status === 412 || e.code === 'content.editor-conflict')) {
      await refreshAfterConflict()
    }
  } finally {
    busy.value = ''
  }
}

function chooseLatest(keepText: boolean) {
  if (!latest.value) return
  accept(latest.value, keepText)
  error.value = ''
}

function chooseLeave(choice: LeaveChoice) {
  const resolve = resolveLeave
  resolveLeave = undefined
  leaveDialog.value?.close()
  resolve?.(choice)
}

async function permitLeave() {
  if (busy.value || uploading.value || resolveLeave) return false
  if (!dirty.value) return true
  const dialog = leaveDialog.value
  if (!dialog) return false
  const choice = await new Promise<LeaveChoice>(resolve => {
    resolveLeave = resolve
    dialog.showModal()
  })
  if (choice === 'stay') return false
  if (choice === 'discard') return true
  return save()
}

async function mayLeave() {
  if (!await permitLeave()) return false
  await cleanupEmpty(draft.value)
  return true
}

function pageHide(event: PageTransitionEvent) {
  const current = draft.value
  if (event.persisted || busy.value || uploading.value || dirty.value || !current?.draftBranch ||
      temporary.get(current.draftBranch) !== current.revision) return
  sessionStorage.setItem(cleanupKey(), current.draftBranch)
  void cleanupEmpty(current, true)
}

function beforeUnload(event: BeforeUnloadEvent) {
  event.preventDefault()
  event.returnValue = ''
}

function shortcut(event: KeyboardEvent) {
  if (!draft.value?.hasDraft || dialogKind.value || leaveDialog.value?.open || createDialog.value?.open ||
      !(event.ctrlKey || event.metaKey) || event.altKey || event.shiftKey ||
      event.isComposing || event.key.toLowerCase() !== 's') return
  event.preventDefault()
  if (!publishedRevision.value) void save(!!draft.value.conflict)
}

watch(dirty, (changed) => {
  if (changed) window.addEventListener('beforeunload', beforeUnload)
  else window.removeEventListener('beforeunload', beforeUnload)
})
watch(id, load, { immediate: true })
onBeforeRouteLeave(mayLeave)
onBeforeRouteUpdate((to, from) => to.params.id === from.params.id || mayLeave())
onMounted(() => {
  window.addEventListener('keydown', shortcut)
  window.addEventListener('pagehide', pageHide)
})
onBeforeUnmount(() => {
  window.removeEventListener('keydown', shortcut)
  window.removeEventListener('pagehide', pageHide)
  window.removeEventListener('beforeunload', beforeUnload)
})
</script>

<template>
  <header class="head editor-head">
    <div class="heading">
      <RouterLink class="muted" :to="{ name: 'admin-posts' }">← 文章</RouterLink>
      <h1 class="title">{{ draft?.title ?? '编辑文章' }}</h1>
    </div>
    <div v-if="draft" class="actions header-actions">
      <button class="op toolbar" type="button" :disabled="blocked || !draft.hasDraft || !!latest || (!dirty && !draft.conflict)"
        @click="save(!!draft.conflict)">{{ draft.conflict ? '保存解决结果' : '保存草稿' }}</button>
      <button v-if="hasPublishPermission" class="op toolbar fill" type="button" :disabled="blocked || !canPublish"
        :title="draft.canPublish ? `发布到 ${draft.branch}` : '发布需要 GitHub 写入令牌，且文章须未锁定'"
        @click="publish">正式发布</button>
    </div>
  </header>

  <p v-if="!draft && busy" class="muted" role="status">{{ busy }}</p>
  <p v-if="error" class="err" role="alert">{{ error }}</p>
  <button v-if="(!draft || publishedRevision) && !busy && error" class="op toolbar" type="button" @click="load">重新加载</button>

  <template v-if="draft">
    <div class="branch-bar actions" role="group" aria-label="草稿操作">
      <label class="field compact branch-picker" title="切换草稿分支">
        <Icon name="git" :size="15" />
        <select aria-label="草稿分支" :value="draft.hasDraft ? draft.draftBranch : '__none'" :disabled="blocked" @change="switchBranch">
          <option value="__none" disabled>{{ branches.length ? '选择草稿' : '暂无草稿' }}</option>
          <option v-if="branches.includes('') || (draft.hasDraft && !draft.draftBranch)" value="">旧草稿</option>
          <option v-for="name in namedBranches" :key="name" :value="name">{{ name }}</option>
        </select>
      </label>
      <button class="op toolbar quiet" type="button" :disabled="blocked" @click="openCreate">新建分支</button>
      <div class="branch-details actions">
        <button class="op toolbar quiet" type="button" :disabled="blocked || !draft.hasDraft" @click="previewCommit(draft.revision)">预览草稿</button>
        <button class="op toolbar quiet" type="button" :disabled="blocked || !draft.hasDraft" @click="dialogKind = 'history'">提交历史</button>
        <button class="op toolbar quiet" type="button" :disabled="blocked || !draft.hasDraft" @click="dialogKind = 'diff'">查看差异</button>
        <button class="op toolbar quiet" type="button" :disabled="blocked" @click="preview">新标签页预览</button>
      </div>
      <button class="op toolbar quiet danger" type="button" :disabled="blocked || !draft.hasDraft" @click="removeBranch">删除草稿</button>
      <button class="op toolbar baseline" type="button" :aria-pressed="!draft.hasDraft" :disabled="blocked" @click="viewPublished">
        {{ draft.branch }} · 只读基准
      </button>
    </div>
    <AdminDraftDialog v-if="dialogKind" :kind="dialogKind" :post-id="id" :draft="draft"
      @close="dialogKind = undefined" @preview="previewCommit" />
    <dialog ref="createDialog" class="editor-dialog" aria-labelledby="create-draft-title" @cancel.prevent="!busy && createDialog?.close()">
      <form class="dialog-form" @submit.prevent="createBranch">
        <div>
          <h2 id="create-draft-title">新建草稿分支</h2>
          <p>从 <code>{{ draft.branch }}</code> 的已发布版本开始。</p>
        </div>
        <label class="field compact dialog-field">
          <span>分支名</span>
          <input v-model.trim="newBranch" placeholder="例如：第二版"
            pattern="[a-z0-9\p{Lo}][a-z0-9\p{Lo}_\-]*" maxlength="40" required :disabled="blocked" autofocus />
          <small class="muted">可用中文、小写字母、数字、连字符和下划线。</small>
        </label>
        <p v-if="createError" class="err" role="alert">{{ createError }}</p>
        <div class="actions dialog-actions">
          <button class="op toolbar quiet" type="button" :disabled="blocked" @click="createDialog?.close()">取消</button>
          <button class="op toolbar fill" type="submit" :disabled="blocked || !newBranch">{{ busy || '创建分支' }}</button>
        </div>
      </form>
    </dialog>
    <dialog ref="leaveDialog" class="editor-dialog" aria-labelledby="unsaved-draft-title" @cancel.prevent="chooseLeave('stay')">
      <div class="dialog-form">
        <div>
          <h2 id="unsaved-draft-title">还有未保存的修改</h2>
          <p>保存后会在「{{ branchLabel(draft.draftBranch) }}」生成一次草稿提交。</p>
        </div>
        <div class="actions dialog-actions">
          <button class="op toolbar quiet danger" type="button" @click="chooseLeave('discard')">放弃修改</button>
          <button class="op toolbar" type="button" autofocus @click="chooseLeave('stay')">继续编辑</button>
          <button class="op toolbar fill" type="button" :disabled="!!latest" @click="chooseLeave('save')">保存后离开</button>
        </div>
      </div>
    </dialog>
    <section v-if="latest" class="comparison">
      <h2>草稿已更新</h2>
      <p>对照下方编辑区。也可以先把需要的段落合并到编辑区，再保留当前编辑。</p>
      <pre>{{ latest.markdown }}</pre>
      <div class="actions">
        <button class="btn-ghost" type="button" @click="chooseLatest(true)">保留当前编辑</button>
        <button class="btn-ghost" type="button" @click="chooseLatest(false)">使用最新草稿</button>
      </div>
    </section>

    <section v-else-if="draft.conflict" class="comparison">
      <h2>仓库版本有冲突</h2>
      <p>选择一个版本，或直接在下方编辑区手工合并，再保存解决结果。</p>
      <div class="versions">
        <div>
          <h3>仓库最新版</h3>
          <pre>{{ draft.conflict.upstream }}</pre>
          <button class="btn-ghost" type="button" :disabled="!!busy || uploading" @click="markdown = normalizeNewlines(draft.conflict.upstream)">使用仓库版本</button>
        </div>
        <div>
          <h3>已保存草稿</h3>
          <pre>{{ draft.markdown }}</pre>
          <button class="btn-ghost" type="button" :disabled="!!busy || uploading" @click="markdown = normalizeNewlines(draft.markdown)">使用草稿版本</button>
        </div>
      </div>
      <details>
        <summary>查看分歧前的版本</summary>
        <pre>{{ draft.conflict.original }}</pre>
      </details>
    </section>

    <AdminMarkdownEditor :key="id" v-model="markdown" :post-id="id" :draft-branch="draft.hasDraft ? draft.draftBranch : '__published'"
      :site-url="siteUrl" :read-only="!draft.hasDraft" :published-branch="draft.branch" :disabled="blocked"
      @uploading="uploading = $event" />

    <p class="muted footer" role="status" :title="draft.path">{{ busy || notice ||
      (dirty ? '有未保存的编辑' : draft.hasDraft ? '本地草稿' : `${draft.branch} · 对照基准`) }}</p>
  </template>
</template>

<style scoped>
.editor-head { display: flex; justify-content: space-between; align-items: end; flex-wrap: wrap; gap: .65rem 1rem; padding-bottom: .75rem; }
.heading { min-width: 0; }
.branch-picker { display: flex; align-items: center; gap: .35rem; margin: 0; }
.branch-picker select { max-width: 10rem; }
.branch-bar { margin-bottom: .65rem; }
.branch-bar, .branch-details { gap: .15rem; }
.branch-details { border-inline: 1px solid var(--border); margin-inline: .25rem; padding-inline: .25rem; }
.baseline { margin-inline-start: auto; }
.comparison { border-bottom: 1px dashed var(--border); margin-bottom: 1rem; padding-bottom: 1rem; }
.versions { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 20rem), 1fr)); gap: 1rem; }
.comparison pre { max-height: 18rem; overflow: auto; white-space: pre-wrap; overflow-wrap: anywhere; }
.comparison details { margin-top: 1rem; }
.actions { display: flex; align-items: center; flex-wrap: wrap; gap: .5rem; }
.editor-dialog { width: min(27rem, calc(100% - 1.5rem)); box-sizing: border-box; padding: 0; border: 1px solid var(--border);
  border-radius: .65rem; background: var(--bg-elev-strong); color: var(--text); }
.editor-dialog::backdrop { background: rgb(0 0 0 / 28%); }
.dialog-form { display: grid; gap: .9rem; padding: 1.1rem; }
.dialog-form h2 { margin: 0; font-size: 1.05rem; }
.dialog-form p { margin: .25rem 0 0; font-size: .83rem; }
.dialog-form p:not(.err) { color: var(--text-muted); }
.dialog-field { display: grid; gap: .35rem; margin: 0; }
.dialog-actions { justify-content: end; }
.footer { margin: .45rem 0 0; font-size: .75rem; }
@media (max-width: 450px) {
  .header-actions { gap: .3rem; }
  .branch-picker select { max-width: 8rem; }
  .branch-details { border: 0; margin-inline: 0; padding-inline: 0; }
}
</style>
