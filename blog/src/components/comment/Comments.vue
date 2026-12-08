<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useComments } from '@/composables/useComments'
import { useAuth } from '@/composables/useAuth'
import { useAuthorProfile } from '@/composables/useAuthorProfile'
import CommentForm from './CommentForm.vue'
import CommentFloor from './CommentFloor.vue'
import { Icon } from '@blog/common/components'
import { blockHtml } from '@/site/profile'

const props = defineProps<{
  /** 文章 slug */
  slug: string
}>()

const {
  floors,
  totalCount,
  loading,
  error,
  loaded,
  refresh,
  addFloor,
  addReply,
  removeFloor,
  removeReply,
} = useComments(props.slug)

const { state: auth, ensureInit } = useAuth()
onMounted(() => { void ensureInit() })

const currentUser = computed(() => auth.user)

/** 切换文章时刷新评论 */
watch(
  () => props.slug,
  () => {
    void refresh()
  }
)

/* ============ 表单预填（仅本地体验：记住上次填的昵称/邮箱/网站） ============ */
const { profile, remember: rememberProfile } = useAuthorProfile('comments')

const submitting = ref(false)
const submitError = ref('')

async function onSubmitFloor(payload: {
  author: string
  email: string
  website?: string
  content: string
}) {
  if (submitting.value) return
  submitting.value = true
  submitError.value = ''
  try {
    await addFloor(payload)
    rememberProfile(payload)
  } catch (e) {
    submitError.value = (e as Error).message
  } finally {
    submitting.value = false
  }
}

async function onSubmitReply(
  floorId: number,
  payload: {
    author: string
    email: string
    website?: string
    content: string
    parentId?: string
  }
) {
  if (submitting.value) return
  submitting.value = true
  submitError.value = ''
  try {
    await addReply(floorId, payload)
    rememberProfile(payload)
  } catch (e) {
    submitError.value = (e as Error).message
  } finally {
    submitting.value = false
  }
}

async function onRemoveFloor(floorId: number) {
  try {
    await removeFloor(floorId)
  } catch (e) {
    submitError.value = (e as Error).message
  }
}

async function onRemoveReply(floorId: number, replyId: string) {
  try {
    await removeReply(floorId, replyId)
  } catch (e) {
    submitError.value = (e as Error).message
  }
}

const sortedFloors = computed(() =>
  [...floors.value].sort((a, b) => a.id - b.id)
)

const guidelinesOpen = ref(false)
function toggleGuidelines() {
  guidelinesOpen.value = !guidelinesOpen.value
}
</script>

<template>
  <section class="comments" aria-label="评论区">
    <header class="head">
      <h2 class="title">
        <span>讨论</span>
        <span class="count">{{ totalCount }} 条</span>
      </h2>
      <button class="guide-btn" type="button" @click="toggleGuidelines">
        <Icon name="info" :size="13" />
        <span>讨论准则</span>
      </button>
    </header>

    <!-- 讨论准则 / 隐私说明 -->
    <Transition name="fade">
      <aside v-if="guidelinesOpen" class="guidelines glass">
        <h3>讨论准则与隐私说明</h3>
        <div class="rich-text" v-html="blockHtml('comment-guidelines')" />
        <button class="guide-close" type="button" @click="guidelinesOpen = false">
          知道了
        </button>
      </aside>
    </Transition>

    <p v-if="error" class="comments-err">{{ error }}</p>
    <p v-if="submitError" class="comments-err">{{ submitError }}</p>

    <!-- 楼层列表 -->
    <div v-if="sortedFloors.length" class="floor-list">
      <CommentFloor
        v-for="f in sortedFloors"
        :key="f.id"
        :floor="f"
        :slug="slug"
        :default-author="profile.author"
        :default-email="profile.email"
        :default-website="profile.website"
        :current-user="currentUser"
        :submitting="submitting"
        @reply="onSubmitReply"
        @remove="onRemoveFloor"
        @remove-reply="onRemoveReply"
      />
    </div>
    <div v-else-if="loading && !loaded" class="empty">
      <span>加载评论中…</span>
    </div>
    <div v-else class="empty">
      <span>还没有评论。</span>
      <span class="empty-sub">来抢一个沙发吧 ☕</span>
    </div>

    <!-- 主表单：发表新楼层 -->
    <div class="new-floor">
      <h3 class="new-title">写下评论</h3>
      <p class="new-sub">
        留下你的想法。
        <button class="link" @click="toggleGuidelines">查看讨论准则</button>
      </p>
      <CommentForm
        submit-label="发表评论"
        placeholder="写下你的想法… 支持完整 Markdown"
        :initial-author="profile.author"
        :initial-email="profile.email"
        :initial-website="profile.website"
        :current-user="currentUser"
        :submitting="submitting"
        @submit="onSubmitFloor"
      />
    </div>
  </section>
</template>

<style scoped>
.comments {
  margin-top: 3.5rem;
  padding-top: 2rem;
  border-top: 1px solid var(--border);
  display: flex;
  flex-direction: column;
  gap: 1.5rem;
  font-family: var(--font-display);
}

/* ============== 头部 ============== */
.head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.6rem;
  flex-wrap: wrap;
}
.title {
  margin: 0;
  display: inline-flex;
  align-items: center;
  gap: 0.5rem;
  font-size: 1.2rem;
  font-weight: 700;
  color: var(--text);
}
.count {
  font-size: 0.72rem;
  color: var(--text-soft);
  font-variant-numeric: tabular-nums;
  padding: 0;
  background: transparent;
}
.guide-btn {
  display: inline-flex;
  align-items: center;
  gap: 0.35rem;
  padding: 0.2rem 0;
  background: transparent;
  border: 0;
  color: var(--text-muted);
  font-family: var(--font-display);
  font-size: 0.78rem;
  cursor: pointer;
  transition: all var(--transition);
}
.guide-btn:hover {
  color: var(--accent);
}

.floor-list {
  border-top: 1px solid var(--border);
}

.new-floor {
  margin-top: 0.5rem;
  padding-top: 2rem;
  border-top: 1px solid var(--border);
}

.comments-err {
  margin: 0;
  padding: 0.5rem 0.75rem;
  border: 1px dashed var(--danger);
  color: var(--danger);
  border-radius: 6px;
  font-family: var(--font-display);
  font-size: 0.8rem;
}

/* ============== 讨论准则 ============== */
.guidelines {
  padding: 1rem 1.2rem;
  border-radius: var(--radius);
  position: relative;
}
.guidelines h3 {
  margin: 0 0 0.6rem;
  font-size: 0.92rem;
  color: var(--accent);
  font-weight: 700;
  letter-spacing: 0.04em;
}
.guidelines :deep(p) {
  margin: 0 0 0.5rem;
  font-size: 0.82rem;
  color: var(--text-muted);
  line-height: 1.7;
}
.guidelines :deep(ul) {
  margin: 0;
  padding-left: 1.2rem;
  display: flex;
  flex-direction: column;
  gap: 0.35rem;
  font-size: 0.82rem;
  color: var(--text-muted);
  line-height: 1.7;
}
.guidelines :deep(li)::marker { color: var(--accent); }
.guidelines :deep(code) {
  font-family: var(--font-code);
  font-size: 0.85em;
  padding: 0.1em 0.35em;
  background: var(--code-bg);
  border: 1px solid var(--border);
  border-radius: 3px;
  color: var(--accent);
}
.guide-close {
  margin-top: 0.85rem;
  padding: 0.35rem 0.85rem;
  background: var(--accent);
  color: var(--on-accent);
  border: 1px solid var(--accent);
  border-radius: 6px;
  font-family: var(--font-display);
  font-size: 0.78rem;
  cursor: pointer;
  transition: background var(--transition);
}
.guide-close:hover { background: var(--accent-hover); }

/* ============== 楼层列表 ============== */
.floor-list {
  display: flex;
  flex-direction: column;
  margin: 0;
  border-top: 1px solid var(--border);
}

/* ============== 空状态 ============== */
.empty {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 0.3rem;
  padding: 2rem 1rem;
  color: var(--text-soft);
  text-align: center;
}
.empty-sub {
  font-size: 0.82rem;
  color: var(--text-soft);
}

/* ============== 新楼层表单 ============== */
.new-floor {
  display: flex;
  flex-direction: column;
  gap: 0.55rem;
  margin-top: 0.5rem;
  padding-top: 2rem;
  border-top: 1px solid var(--border);
}
.new-title {
  margin: 0;
  font-size: 0.95rem;
  color: var(--text);
  font-weight: 700;
}
.new-sub {
  margin: 0 0 0.2rem;
  font-size: 0.78rem;
  color: var(--text-soft);
}
.link {
  background: transparent;
  border: none;
  color: var(--accent);
  font-family: inherit;
  font-size: inherit;
  cursor: pointer;
  text-decoration: underline;
  text-decoration-color: var(--accent-soft);
  text-underline-offset: 3px;
  padding: 0;
}
.link:hover { text-decoration-color: var(--accent); }

.fade-enter-active,
.fade-leave-active { transition: opacity 220ms ease; }
.fade-enter-from,
.fade-leave-to { opacity: 0; }
</style>
