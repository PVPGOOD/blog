<script setup lang="ts">
import { computed, ref } from 'vue'
import { RouterLink, useRouter } from 'vue-router'
import { getAllTags, getRecentPosts, posts as allPosts } from '@/posts/data'
import { Icon } from '@blog/common/components'

const router = useRouter()
const recent = computed(() => getRecentPosts(6))
const tags = computed(() => getAllTags().slice(0, 14))

const totalPosts = allPosts.length
const totalTags = computed(() => getAllTags().length)

const query = ref('')
function onSubmit(e: Event) {
  e.preventDefault()
  if (!query.value.trim()) {
    router.push('/posts')
    return
  }
  router.push({ path: '/posts', query: { q: query.value.trim() } })
}
</script>

<template>
  <aside class="sidebar">
    <form class="search" role="search" @submit="onSubmit">
      <Icon name="search" :size="15" />
      <input
        v-model="query"
        type="search"
        placeholder="搜索文章"
        aria-label="搜索文章"
      />
      <kbd class="kbd">↵</kbd>
    </form>

    <section class="block stats">
      <div class="stat">
        <span class="stat-num">{{ totalPosts }}</span>
        <span class="stat-label">篇文章</span>
      </div>
      <div class="stat">
        <span class="stat-num">{{ totalTags }}</span>
        <span class="stat-label">个标签</span>
      </div>
    </section>

    <section class="block">
      <h3 class="block-title">
        <span>RECENT</span>
      </h3>
      <ul class="recent-list">
        <li v-for="p in recent" :key="p.slug">
          <RouterLink :to="`/post/${p.slug}`" class="recent-link">
            <span class="recent-title">{{ p.title }}</span>
            <span class="recent-meta">
              <span v-if="p.category" class="recent-cat">{{ p.category }}</span>
              <span v-if="p.category" class="dot">·</span>
              <span>{{ p.date }}</span>
            </span>
          </RouterLink>
        </li>
      </ul>
    </section>

    <section class="block">
      <h3 class="block-title">
        <span>TAGS</span>
      </h3>
      <div class="tag-cloud">
        <RouterLink
          v-for="t in tags"
          :key="t.name"
          :to="`/tags/${encodeURIComponent(t.name)}`"
          class="tag"
        >
          {{ t.name }}
          <span class="count">{{ t.count }}</span>
        </RouterLink>
      </div>
    </section>
  </aside>
</template>

<style scoped>
.sidebar {
  display: flex;
  flex-direction: column;
  gap: 1.1rem;
  position: sticky;
  top: 88px;
}

.search {
  display: flex;
  align-items: center;
  gap: 0.55rem;
  padding: 0.6rem 0.85rem;
  color: var(--text-muted);
  transition: border-color var(--transition);
}
.search:focus-within { border-color: var(--accent); }
.search input {
  flex: 1;
  background: transparent;
  border: none;
  outline: none;
  font: inherit;
  color: var(--text);
  font-family: var(--font-display);
  font-size: 0.88rem;
}
.search input::placeholder { color: var(--text-soft); }
.kbd {
  font-family: var(--font-display);
  font-size: 0.7rem;
  padding: 0.05rem 0.35rem;
  background: var(--bg-soft);
  border: 1px solid var(--border);
  border-radius: 4px;
  color: var(--text-soft);
}

.block { padding: 1.1rem 1.2rem; }
.block-title {
  margin: 0 0 0.95rem;
  font-size: 0.78rem;
  text-transform: uppercase;
  letter-spacing: 0.1em;
  color: var(--text-soft);
  font-family: var(--font-display);
  font-weight: 600;
  display: flex;
  align-items: center;
  gap: 0.5rem;
}
.block-title::after {
  content: '';
  flex: 1;
  height: 1px;
  background-image: linear-gradient(
    to right,
    var(--border-strong) 50%,
    transparent 50%
  );
  background-size: 6px 1px;
  background-repeat: repeat-x;
}

/* 统计 */
.stats {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 0;
}
.stat {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 0.2rem;
  padding: 0.6rem 0;
  position: relative;
}
.stat:first-child::after {
  content: '';
  position: absolute;
  right: 0;
  top: 20%;
  bottom: 20%;
  width: 1px;
  border-right: 1px dashed var(--border-strong);
}
.stat-num {
  font-family: var(--font-display);
  font-size: 1.4rem;
  font-weight: 700;
  color: var(--accent);
  line-height: 1;
}
.stat-label {
  font-family: var(--font-display);
  font-size: 0.7rem;
  text-transform: uppercase;
  letter-spacing: 0.08em;
  color: var(--text-soft);
}

/* Recent posts 列表 */
.recent-list {
  list-style: none;
  margin: 0;
  padding: 0;
  display: flex;
  flex-direction: column;
}
.recent-list li + li {
  border-top: 1px dashed var(--border);
}
.recent-link {
  display: flex;
  flex-direction: column;
  gap: 0.2rem;
  padding: 0.5rem 0;
  text-decoration: none;
  color: var(--text);
  transition: color var(--transition);
}
.recent-link:hover { color: var(--accent); }
.recent-title {
  font-family: var(--font-display);
  font-size: 0.85rem;
  font-weight: 500;
  line-height: 1.4;
  display: -webkit-box;
  -webkit-line-clamp: 2;
  -webkit-box-orient: vertical;
  overflow: hidden;
}
.recent-meta {
  display: inline-flex;
  align-items: center;
  gap: 0.3rem;
  font-family: var(--font-display);
  font-size: 0.7rem;
  color: var(--text-soft);
}
.recent-cat { color: var(--accent); }
.recent-meta .dot { opacity: 0.5; }

.tag-cloud {
  display: flex;
  flex-wrap: wrap;
  gap: 0.4rem;
}
.tag {
  display: inline-flex;
  align-items: center;
  gap: 0.35rem;
  padding: 0.22rem 0.6rem;
  background: var(--bg-soft);
  border: 1px solid var(--border);
  border-radius: 999px;
  font-family: var(--font-display);
  font-size: 0.74rem;
  color: var(--text-muted);
  transition: all var(--transition);
}
.tag:hover {
  color: var(--accent);
  border-color: var(--accent);
  background: var(--accent-soft);
  transform: translateY(-1px);
}
.count {
  font-size: 0.66rem;
  color: var(--text-soft);
}

@media (max-width: 980px) {
  .sidebar { position: static; }
}

/* 与主页一致的轻量信息栏。 */
.sidebar {
  gap: 0;
}

.search {
  min-height: 42px;
  padding: 0.55rem 0.75rem;
  border: 1px solid var(--border);
  border-radius: 10px;
  background: transparent;
}

.search:focus-within { border-color: var(--border-strong); }
.kbd { border-radius: 6px; background: transparent; }

.block {
  padding: 1.15rem 0;
  border-bottom: 1px solid var(--border);
  background: transparent;
}

.stats {
  display: flex;
  gap: 1.2rem;
  padding: 0.9rem 0;
}

.stat {
  flex-direction: row;
  gap: 0.3rem;
  padding: 0;
}

.stat:first-child::after {
  position: static;
  width: 1px;
  height: 0.8rem;
  margin-left: 0.9rem;
  border: 0;
  background: var(--border-strong);
}

.stat-num {
  color: var(--text);
  font-size: 0.76rem;
  font-weight: 600;
}

.stat-label {
  font-size: 0.7rem;
  text-transform: none;
  letter-spacing: 0;
}

.block-title {
  margin-bottom: 0.65rem;
  color: var(--text-soft);
  font-family: var(--font-code);
  font-size: 0.62rem;
  letter-spacing: 0.14em;
}
.block-title::after { display: none; }

.recent-list li + li { border-top: 1px solid var(--border); }
.recent-link { padding: 0.65rem 0; }
.recent-title { font-size: 0.8rem; font-weight: 500; }
.recent-meta { font-size: 0.66rem; }

.tag-cloud { gap: 0.35rem 0.65rem; }
.tag {
  gap: 0.25rem;
  padding: 0;
  border: 0;
  border-radius: 0;
  background: transparent;
  color: var(--text-muted);
  font-size: 0.7rem;
}
.tag::before { color: var(--text-soft); content: '#'; }
.tag:hover {
  border: 0;
  background: transparent;
  color: var(--accent);
  transform: none;
}
.count { font-size: 0.62rem; }
</style>
