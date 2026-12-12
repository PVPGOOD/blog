<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { Icon } from '@blog/common/components'
import { fetchDraftDiff, fetchDraftHistory, type ArticleDraft, type ArticleDraftCommit } from '@/api/content'
import { formatApiError } from '@/api/http'
import AdminDraftDiff from './AdminDraftDiff.vue'

const props = defineProps<{ kind: 'history' | 'diff'; postId: string; draft: ArticleDraft }>()
const emit = defineEmits<{ close: []; preview: [revision: string] }>()
const dialog = ref<HTMLDialogElement>()
const history = ref<ArticleDraftCommit[]>([])
const from = ref('')
const to = ref('')
const patch = ref<string>()
const busy = ref(false)
const error = ref('')
const date = new Intl.DateTimeFormat('zh-CN', { dateStyle: 'medium', timeStyle: 'short' })
const heading = computed(() => props.kind === 'history' ? '草稿提交历史' : `与 ${props.draft.branch} 的差异`)

function message(text: string) {
  if (text === 'Save article draft') return '保存草稿'
  if (text === 'Resolve draft conflict') return '解决冲突'
  return text
}

async function compare(comparison?: { from: string; to: string }) {
  busy.value = true
  error.value = ''
  patch.value = undefined
  try {
    patch.value = (await fetchDraftDiff(props.postId, props.draft.draftBranch, props.draft.revision, comparison)).patch
  } catch (e) {
    error.value = formatApiError(e, '无法读取差异')
  } finally {
    busy.value = false
  }
}

onMounted(async () => {
  dialog.value?.showModal()
  if (props.kind === 'diff') {
    await compare()
    return
  }
  busy.value = true
  try {
    history.value = await fetchDraftHistory(props.postId, props.draft.draftBranch)
    to.value = history.value[0]?.revision ?? ''
    from.value = history.value[1]?.revision ?? ''
  } catch (e) {
    error.value = formatApiError(e, '无法读取提交历史')
  } finally {
    busy.value = false
  }
})
</script>

<template>
  <dialog ref="dialog" class="draft-dialog" :class="{ wide: kind === 'diff' || patch !== undefined }"
    aria-labelledby="draft-dialog-heading" @close="emit('close')">
    <header class="dialog-heading">
      <div>
        <h2 id="draft-dialog-heading">{{ heading }}</h2>
        <small class="muted">{{ draft.draftBranch || '旧草稿' }}</small>
      </div>
      <button class="op toolbar quiet square" type="button" aria-label="关闭" title="关闭" autofocus @click="dialog?.close()">
        <Icon name="close" :size="15" />
      </button>
    </header>
    <div class="dialog-body">
      <p v-if="busy" class="muted" role="status">正在读取…</p>
      <p v-if="error" class="err" role="alert">{{ error }}</p>
      <template v-if="kind === 'history'">
        <form v-if="history.length >= 2" class="commit-picker" @submit.prevent="compare({ from, to })">
          <label class="field compact">
            <small class="muted">原版本</small>
            <select v-model="from" :disabled="busy" @change="patch = undefined">
              <option v-for="commit in history" :key="commit.revision" :value="commit.revision">{{ commit.revision.slice(0, 8) }} · {{ message(commit.message) }}</option>
            </select>
          </label>
          <label class="field compact">
            <small class="muted">对比版本</small>
            <select v-model="to" :disabled="busy" @change="patch = undefined">
              <option v-for="commit in history" :key="commit.revision" :value="commit.revision">{{ commit.revision.slice(0, 8) }} · {{ message(commit.message) }}</option>
            </select>
          </label>
          <button class="op toolbar" type="submit" :disabled="busy || from === to">比对提交</button>
        </form>
        <p v-if="!busy && !error && !history.length" class="muted">还没有草稿提交。</p>
        <details v-else-if="history.length" class="commit-history" :open="patch === undefined && !busy">
          <summary>{{ history.length }} 次草稿提交</summary>
          <ul>
            <li v-for="item in history" :key="item.revision">
              <code>{{ item.revision.slice(0, 8) }}</code>
              <span>{{ message(item.message) }}</span>
              <time class="muted" :datetime="item.savedAt">{{ date.format(new Date(item.savedAt)) }}</time>
              <button class="op toolbar quiet" type="button" @click="emit('preview', item.revision)">预览此版本</button>
            </li>
          </ul>
        </details>
      </template>
      <AdminDraftDiff v-if="patch !== undefined" :patch="patch"
        :left="kind === 'diff' ? `${draft.branch} · 只读基准` : `原版本 · ${from.slice(0, 8)}`"
        :right="kind === 'diff' ? draft.draftBranch || '旧草稿' : `对比版本 · ${to.slice(0, 8)}`" />
    </div>
  </dialog>
</template>

<style scoped>
.draft-dialog {
  width: min(42rem, calc(100% - 1.5rem));
  max-height: min(85dvh, 60rem);
  padding: 0;
  border: 1px solid var(--border);
  border-radius: .65rem;
  background: var(--bg-elev-strong);
  color: var(--text);
}
.draft-dialog.wide { width: min(72rem, calc(100% - 1.5rem)); }
.draft-dialog::backdrop { background: rgb(0 0 0 / 28%); }
.dialog-heading { position: sticky; top: 0; z-index: 2; display: flex; justify-content: space-between; gap: 1rem;
  padding: .8rem 1rem; background: var(--bg-elev-strong); border-bottom: 1px solid var(--border); }
.dialog-heading h2 { margin: 0; font-size: 1.05rem; }
.dialog-body { padding: .8rem 1rem 1rem; }
.commit-picker { display: flex; flex-wrap: wrap; align-items: end; gap: .5rem; }
.commit-picker .field { display: grid; gap: .15rem; margin: 0; }
.commit-history { margin-block: .7rem; }
.commit-history summary { cursor: pointer; color: var(--text-muted); }
.commit-history ul { list-style: none; padding: 0; margin: .35rem 0 0; max-height: 15rem; overflow: auto; }
.commit-history li { display: flex; align-items: center; flex-wrap: wrap; gap: .45rem; border-bottom: 1px solid var(--border); }
.commit-history time { font-size: .78rem; margin-inline-start: auto; }
</style>
