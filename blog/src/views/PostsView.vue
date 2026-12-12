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

const query = ref('')
const page = ref<number>(Number(route.query.page) || 1)

watchEffect(() => {
  query.value = typeof route.query.q === 'string' ? route.query.q : ''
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
  <div class="posts-page">
    <header class="head">
      <h1 class="title">{{ pageText('posts').title }}</h1>

      <form class="search" role="search" @submit.prevent="updateQuery">
        <Icon name="search" :size="16" aria-hidden="true" />
        <input v-model="query" type="search" aria-label="搜索文章" placeholder="搜索文章、标签或分类" @input="updateQuery" />
        <button v-if="query" type="button" class="clear" aria-label="清除搜索" @click="query = ''; updateQuery()">
          <Icon name="close" :size="14" />
        </button>
      </form>
    </header>

    <section class="results" aria-label="文章列表">
      <p v-if="postsState.loaded" class="count" role="status">
        {{ query.trim() ? `找到 ${filtered.length} 篇文章` : `共 ${posts.length} 篇文章` }}
      </p>
      <div v-if="pageItems.length" class="list">
        <PostCard v-for="post in pageItems" :key="post.slug" :post="post" compact />
      </div>
      <div v-else-if="postsState.loading" class="empty">
        <p>加载文章中…</p>
      </div>
      <div v-else-if="postsState.error" class="empty">
        <p>无法加载文章列表：{{ postsState.error }}</p>
        <button class="reset" type="button" @click="loadPosts()">重新加载</button>
      </div>
      <div v-else-if="query" class="empty">
        <p>没有匹配的文章。</p>
        <button class="reset" type="button" @click="query = ''; updateQuery()">清除搜索</button>
      </div>
      <div v-else class="empty">
        <p>还没有任何文章。</p>
      </div>

      <nav v-if="totalPages > 1" class="pager" aria-label="分页">
        <button class="pager-btn" :disabled="page <= 1" @click="goTo(page - 1)">
          <Icon name="arrow-left" :size="14" /> 上一页
        </button>
        <span class="pager-info">第 {{ page }} / {{ totalPages }} 页</span>
        <button class="pager-btn" :disabled="page >= totalPages" @click="goTo(page + 1)">
          下一页 <Icon name="arrow-right" :size="14" />
        </button>
      </nav>
    </section>
  </div>
</template>

<style scoped>
.posts-page {
  display: grid;
  grid-template-areas: "search" "results";
  align-items: start;
  gap: 1.5rem;
  width: min(100%, 64rem);
  margin-inline: auto;
  padding-block: clamp(1.25rem, 4vw, 3rem) 2rem;
}

.head { grid-area: search; min-width: 0; }
.results { grid-area: results; min-width: 0; }

@media (min-width: 800px) {
  .posts-page {
    --sidebar-width: 16rem;
    --column-gap: clamp(2rem, 5vw, 4rem);
    position: relative;
    align-self: stretch;
    grid-template-areas: "results search";
    grid-template-columns: minmax(0, 1fr) minmax(0, var(--sidebar-width));
    column-gap: var(--column-gap);
  }

  .posts-page::before {
    content: '';
    position: absolute;
    inset-block: 0.75rem;
    inset-inline-end: calc(var(--sidebar-width) + var(--column-gap) / 2);
    border-inline-start: 1px dashed var(--border-strong);
    pointer-events: none;
  }
}

.title {
  font-family: var(--font-display);
  font-size: clamp(1.35rem, 2.5vw, 1.6rem);
  margin: 0;
  line-height: 1.3;
  letter-spacing: -0.02em;
  text-align: center;
}
.count {
  margin: 0;
  padding-bottom: 0.65rem;
  border-bottom: 1px solid var(--border);
  color: var(--text-soft);
  font-size: 0.8rem;
}

.search {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  width: min(100%, 28rem);
  margin: 0.8rem auto 0;
  padding: 0.55rem 0.75rem;
  border: 1px dashed var(--border-strong);
  border-radius: var(--radius);
  background: transparent;
  color: var(--text-muted);
  transition: border-color var(--transition);
}
@media (min-width: 800px) {
  .search {
    width: min(100%, 14rem);
    margin-inline: auto 0;
  }
}
.search:focus-within { border-color: var(--accent); outline: 1px solid var(--accent); }
.search input {
  min-width: 0;
  flex: 1;
  background: transparent;
  border: none;
  outline: none;
  font: inherit;
  font-family: var(--font-display);
  color: var(--text);
  font-size: 0.92rem;
}
.search input::-webkit-search-cancel-button { appearance: none; }
.search input::placeholder { color: var(--text-soft); }
.clear {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 22px;
  height: 22px;
  background: transparent;
  border: none;
  border-radius: 50%;
  color: var(--text-muted);
}
.clear:hover { color: var(--accent); }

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
.reset {
  background: transparent;
  color: var(--text-muted);
  border: 1px solid var(--border);
  padding: 0.35rem 0.75rem;
  border-radius: 0.4rem;
  font: inherit;
}
.reset:hover { color: var(--accent); }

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
  background: transparent;
  border: 1px solid var(--border);
  border-radius: 0.4rem;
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
</style>
