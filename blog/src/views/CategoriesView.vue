<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink, useRoute } from 'vue-router'
import { posts } from '@/posts/data'
import { site, pageText } from '@/site/profile'
import PostCard from '@/components/post/PostCard.vue'
import { Icon } from '@blog/common/components'
import { useSeo } from '@/composables/useSeo'
import { safeDecode } from '@blog/common'

interface SeriesEntry {
  name: string
  description: string
  count: number
  latestDate: string | null
}

const route = useRoute()
const currentCategory = computed(() => (route.params.name as string) || '')
const currentCategoryDecoded = computed(() => safeDecode(currentCategory.value))

const entries = computed<SeriesEntry[]>(() => {
  const stats = new Map<string, { count: number; latestDate: string }>()
  posts.forEach((post) => {
    const name = post.category || '未分类'
    const current = stats.get(name)
    if (!current) {
      stats.set(name, { count: 1, latestDate: post.date })
      return
    }
    current.count += 1
    if (+new Date(post.date) > +new Date(current.latestDate)) current.latestDate = post.date
  })

  const configured = site.series.map((item) => {
    const stat = stats.get(item.key)
    stats.delete(item.key)
    return {
      name: item.name,
      description: item.description,
      count: stat?.count ?? 0,
      latestDate: stat?.latestDate ?? null,
    }
  })

  const other = [...stats.entries()].map(([name, stat]) => ({
    name,
    description: '尚未归入固定系列的文章',
    count: stat.count,
    latestDate: stat.latestDate,
  }))

  return [...configured, ...other]
})

const filtered = computed(() => {
  if (!currentCategory.value) return []
  return posts.filter((post) => (post.category || '未分类') === currentCategoryDecoded.value)
})

const currentEntry = computed(() =>
  entries.value.find((item) => item.name === currentCategoryDecoded.value)
)

function formatMonth(date: string | null): string {
  if (!date) return '等待第一篇文章'
  return new Date(date).toLocaleDateString('zh-CN', { year: 'numeric', month: 'long' })
}

useSeo(() => {
  if (currentCategory.value) {
    const name = currentCategoryDecoded.value
    return {
      title: `${pageText('categories').title}：${name}`,
      description: `系列「${name}」下的全部文章，共 ${filtered.value.length} 篇。`,
    }
  }
  return {
    title: pageText('categories').title,
    description: pageText('categories').seoDescription ?? pageText('categories').intro,
  }
})
</script>

<template>
  <div class="series-page">
    <template v-if="!currentCategory">
      <header class="page-intro fade-up">
        <span class="page-label">SERIES</span>
        <h1>{{ pageText('categories').title }}</h1>
        <p v-if="pageText('categories').intro">{{ pageText('categories').intro }}</p>
      </header>

      <nav class="series-index fade-up" aria-label="文章系列">
        <RouterLink
          v-for="item in entries"
          :key="item.name"
          :to="`/categories/${encodeURIComponent(item.name)}`"
          class="series-entry"
        >
          <div class="entry-main">
            <h2>{{ item.name }}</h2>
            <p>{{ item.description }}</p>
          </div>
          <div class="entry-meta">
            <span>{{ item.count ? `${item.count} 篇文章` : '待续' }}</span>
            <span>{{ formatMonth(item.latestDate) }}</span>
          </div>
          <Icon name="arrow-right" :size="15" class="entry-arrow" />
        </RouterLink>
      </nav>
    </template>

    <template v-else>
      <header class="series-detail fade-up">
        <RouterLink to="/categories" class="back">
          <Icon name="arrow-left" :size="14" /> 所有系列
        </RouterLink>
        <span class="page-label">SERIES</span>
        <h1>{{ currentCategoryDecoded }}</h1>
        <p>{{ currentEntry?.description || '这个系列下的全部文章。' }}</p>
        <span class="detail-count">{{ filtered.length }} 篇文章</span>
      </header>

      <div v-if="filtered.length" class="post-list fade-up">
        <PostCard v-for="(post, index) in filtered" :key="post.slug" :post="post" :index="index" />
      </div>
      <div v-else class="empty-series fade-up">
        <p>这个系列还没有文章。</p>
        <RouterLink to="/posts">先看看其它内容</RouterLink>
      </div>
    </template>
  </div>
</template>

<style scoped>
.series-page {
  width: min(100%, 900px);
  margin: 0 auto;
  padding: 2.4rem 0 3.5rem;
}

.page-intro,
.series-detail {
  max-width: 620px;
  padding: 1.8rem 0 3rem;
}

.page-label {
  color: var(--accent);
  font-family: var(--font-code);
  font-size: 0.65rem;
  font-weight: 700;
  letter-spacing: 0.14em;
}

.page-intro h1,
.series-detail h1 {
  margin: 0.3rem 0 0.65rem;
  color: var(--text);
  font-family: var(--font-display);
  font-size: clamp(1.8rem, 4vw, 2.5rem);
  letter-spacing: -0.035em;
  line-height: 1.2;
}

.page-intro p,
.series-detail p {
  margin: 0;
  color: var(--text-muted);
  font-size: 0.92rem;
  line-height: 1.75;
}

.series-index {
  border-top: 1px solid var(--border);
}

.series-entry {
  display: grid;
  grid-template-columns: minmax(0, 1.5fr) minmax(150px, 0.65fr) 20px;
  gap: 1.5rem;
  align-items: center;
  min-height: 92px;
  padding: 1rem 0.25rem;
  border-bottom: 1px solid var(--border);
}

.entry-main h2 {
  margin: 0;
  color: var(--text);
  font-family: var(--font-display);
  font-size: 1.08rem;
  font-weight: 650;
}

.entry-main p {
  margin: 0.25rem 0 0;
  color: var(--text-soft);
  font-size: 0.8rem;
}

.entry-meta {
  display: flex;
  flex-direction: column;
  align-items: flex-end;
  gap: 0.15rem;
  color: var(--text-soft);
  font-size: 0.7rem;
}

.entry-arrow {
  color: var(--text-soft);
  transition: color var(--transition), transform var(--transition);
}

.series-entry:hover h2,
.series-entry:hover .entry-arrow { color: var(--accent); }
.series-entry:hover .entry-arrow { transform: translateX(3px); }

.back {
  display: inline-flex;
  align-items: center;
  gap: 0.3rem;
  margin-bottom: 2rem;
  color: var(--text-soft);
  font-family: var(--font-display);
  font-size: 0.78rem;
}

.detail-count {
  display: inline-block;
  margin-top: 1rem;
  color: var(--text-soft);
  font-family: var(--font-code);
  font-size: 0.72rem;
}

.post-list {
  display: grid;
  gap: 1rem;
}

.empty-series {
  padding: 2rem 0;
  border-top: 1px solid var(--border);
  color: var(--text-muted);
}

.empty-series p { margin: 0 0 0.5rem; }
.empty-series a { color: var(--accent); font-size: 0.85rem; }

@media (max-width: 640px) {
  .series-page { padding-top: 0.5rem; }
  .page-intro,
  .series-detail { padding: 1.8rem 0 2.4rem; }
  .series-entry { grid-template-columns: minmax(0, 1fr) auto; gap: 0.75rem; }
  .entry-meta { display: none; }
}
</style>
