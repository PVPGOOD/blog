<script setup lang="ts">
import { computed, ref, watchEffect } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { posts, postsState, loadPosts } from '@/posts/data'
import PostCard from '@/components/post/PostCard.vue'
import { Icon } from '@blog/common/components'
import { site, pageText } from '@/site/profile'
import { useSeo } from '@/composables/useSeo'

const route = useRoute()
const router = useRouter()

const query = ref<string>((route.query.q as string) || '')
const page = ref<number>(Number(route.query.page) || 1)

watchEffect(() => {
  query.value = (route.query.q as string) || ''
  page.value = Number(route.query.page) || 1
})

const filtered = computed(() => {
  const q = query.value.trim().toLowerCase()
  if (!q) return posts
  return posts.filter((p) =>
    p.title.toLowerCase().includes(q) ||
    p.description.toLowerCase().includes(q) ||
    p.tags.some((t) => t.toLowerCase().includes(q)) ||
    (p.category && p.category.toLowerCase().includes(q))
  )
})

const perPage = computed(() => site.postsPerPage)
const totalPages = computed(() => Math.max(1, Math.ceil(filtered.value.length / perPage.value)))
const pageItems = computed(() => {
  const start = (page.value - 1) * perPage.value
  return filtered.value.slice(start, start + perPage.value)
})

function updateQuery() {
  router.replace({
    query: {
      ...(query.value ? { q: query.value } : {}),
    },
  })
  page.value = 1
}

function goTo(n: number) {
  if (n < 1 || n > totalPages.value) return
  router.push({
    query: {
      ...(query.value ? { q: query.value } : {}),
      ...(n > 1 ? { page: String(n) } : {}),
    },
  })
}

useSeo(() => ({
  title: query.value ? `搜索：${query.value}` : pageText('posts').title,
  description: query.value
    ? `搜索 "${query.value}" 的文章结果`
    : pageText('posts').seoDescription ?? pageText('posts').intro,
}))
</script>

<template>
  <section class="head fade-up">
    <div class="title-row">
      <h1 class="title">{{ pageText('posts').title }}</h1>
      <span class="kbd-hint">{{ filtered.length }} / {{ posts.length }}</span>
    </div>
    <p v-if="pageText('posts').intro" class="muted desc">{{ pageText('posts').intro }}</p>

    <form class="search glass" role="search" @submit.prevent="updateQuery">
      <Icon name="search" :size="16" />
      <input
        v-model="query"
        type="search"
        placeholder="Search by keyword, tag or category..."
        @input="updateQuery"
      />
      <button v-if="query" type="button" class="clear" @click="query = ''; updateQuery()">
        <Icon name="close" :size="14" />
      </button>
    </form>
  </section>

  <hr class="hr-dashed" />

  <div v-if="pageItems.length" class="list">
    <PostCard
      v-for="(p, i) in pageItems"
      :key="p.slug"
      :post="p"
      :index="(page - 1) * site.postsPerPage + i"
    />
  </div>
  <div v-else-if="postsState.loading" class="empty glass">
    <p>加载文章中…</p>
  </div>
  <div v-else-if="postsState.error" class="empty glass">
    <p>无法加载文章列表：{{ postsState.error }}</p>
    <button class="reset" type="button" @click="loadPosts()">重新加载</button>
  </div>
  <div v-else-if="query" class="empty glass">
    <p>没有匹配的文章。</p>
    <button class="reset" @click="query = ''; updateQuery()">清除搜索</button>
  </div>
  <div v-else class="empty glass">
    <p>还没有任何文章。</p>
    <span class="empty-sub">登录后台后即可发布第一篇文章。</span>
  </div>

  <nav v-if="totalPages > 1" class="pager" aria-label="分页">
    <button class="pager-btn" :disabled="page <= 1" @click="goTo(page - 1)">
      <Icon name="arrow-left" :size="14" /> Prev
    </button>
    <span class="pager-info">
      <span class="cur">{{ page }}</span>
      <span class="sep">/</span>
      <span>{{ totalPages }}</span>
    </span>
    <button class="pager-btn" :disabled="page >= totalPages" @click="goTo(page + 1)">
      Next <Icon name="arrow-right" :size="14" />
    </button>
  </nav>
</template>

<style scoped>
.head { padding: 1.6rem 0 1.5rem; }
.title-row {
  display: flex;
  align-items: baseline;
  gap: 0.85rem;
}
.title {
  font-family: var(--font-display);
  font-size: 2rem;
  margin: 0 0 0.25rem;
  letter-spacing: -0.02em;
  position: relative;
  padding-left: 0.85rem;
}
.title::before {
  content: '';
  position: absolute;
  left: 0;
  top: 0.25em;
  bottom: 0.25em;
  width: 3px;
  background: var(--accent);
  border-radius: 3px;
}
.kbd-hint {
  font-family: var(--font-display);
  font-size: 0.78rem;
  color: var(--text-soft);
  padding: 0.15rem 0.55rem;
  border: 1px dashed var(--border-strong);
  border-radius: 999px;
}
.desc { margin: 0.4rem 0 1.2rem; }

.search {
  display: flex;
  align-items: center;
  gap: 0.6rem;
  padding: 0.7rem 1rem;
  color: var(--text-muted);
  max-width: 560px;
  transition: border-color var(--transition);
}
.search:focus-within { border-color: var(--accent); }
.search input {
  flex: 1;
  background: transparent;
  border: none;
  outline: none;
  font: inherit;
  font-family: var(--font-display);
  color: var(--text);
  font-size: 0.92rem;
}
.search input::placeholder { color: var(--text-soft); }
.clear {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 22px;
  height: 22px;
  background: var(--bg-soft);
  border: none;
  border-radius: 50%;
  color: var(--text-muted);
}
.clear:hover { color: var(--accent); }

.list {
  display: grid;
  gap: 1rem;
  grid-template-columns: 1fr;
}

.empty {
  padding: 2.5rem 1rem;
  text-align: center;
  color: var(--text-muted);
  font-family: var(--font-display);
  display: flex;
  flex-direction: column;
  gap: 0.85rem;
  align-items: center;
}
.empty-sub {
  font-size: 0.82rem;
  color: var(--text-soft);
}
.reset {
  background: var(--accent);
  color: var(--on-accent);
  border: none;
  padding: 0.4rem 1rem;
  border-radius: 999px;
  font-family: var(--font-display);
  font-size: 0.85rem;
  transition: background var(--transition);
}
.reset:hover { background: var(--accent-hover); }

.pager {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 1rem;
  margin-top: 2rem;
  font-family: var(--font-display);
}
.pager-btn {
  display: inline-flex;
  align-items: center;
  gap: 0.4rem;
  padding: 0.5rem 1rem;
  background: var(--bg-elev);
  backdrop-filter: blur(20px);
  -webkit-backdrop-filter: blur(20px);
  border: 1px solid var(--border);
  border-radius: 999px;
  color: var(--text);
  font: inherit;
  transition: all var(--transition);
}
.pager-btn:hover:not(:disabled) {
  border-color: var(--accent);
  color: var(--accent);
}
.pager-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}
.pager-info {
  display: inline-flex;
  align-items: baseline;
  gap: 0.35rem;
  color: var(--text-muted);
}
.cur { color: var(--accent); font-weight: 700; font-size: 1.1rem; }
.sep { color: var(--text-soft); }
</style>
