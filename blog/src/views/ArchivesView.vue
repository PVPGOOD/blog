<script setup lang="ts">
import { computed, ref } from 'vue'
import { RouterLink } from 'vue-router'
import { posts } from '@/posts/data'
import { site, pageText } from '@/site/profile'
import { shortDate } from '@blog/common'
import { Icon } from '@blog/common/components'
import { useSeo } from '@/composables/useSeo'

const ALL = 'all'
const activeKey = ref<string>(ALL)

const filters = computed(() => [
  { key: ALL, name: '全部', count: posts.length },
  ...site.series.map((item) => ({
    key: item.key,
    name: item.name,
    count: posts.filter((post) => post.category === item.key).length,
  })),
])

const filtered = computed(() =>
  activeKey.value === ALL
    ? posts
    : posts.filter((post) => post.category === activeKey.value)
)

const grouped = computed(() => {
  const map = new Map<number, typeof posts>()
  filtered.value.forEach((post) => {
    const year = new Date(post.date).getFullYear()
    if (!map.has(year)) map.set(year, [])
    map.get(year)!.push(post)
  })
  return [...map.entries()]
    .map(([year, list]) => [
      year,
      list.sort((a, b) => +new Date(b.date) - +new Date(a.date)),
    ] as const)
    .sort((a, b) => b[0] - a[0])
})

useSeo(() => ({
  title: pageText('archives').title,
  description: pageText('archives', { count: posts.length }).seoDescription ?? pageText('archives', { count: posts.length }).intro,
}))
</script>

<template>
  <div class="archives-page">
    <header class="page-intro fade-up">
      <span class="page-label">ARCHIVE</span>
      <h1>{{ pageText('archives').title }}</h1>
      <p v-if="pageText('archives').intro">{{ pageText('archives', { count: posts.length }).intro }}</p>
    </header>

    <nav class="filters fade-up" aria-label="系列筛选">
      <button
        v-for="item in filters"
        :key="item.key"
        type="button"
        :class="{ active: activeKey === item.key }"
        @click="activeKey = item.key"
      >
        {{ item.name }}
        <span>{{ item.count }}</span>
      </button>
    </nav>

    <Transition name="fade" mode="out-in">
      <div v-if="filtered.length" :key="activeKey" class="archive fade-up">
        <section v-for="[year, list] in grouped" :key="year" class="year-group">
          <header class="year-head">
            <h2>{{ year }}</h2>
            <span>{{ list.length }} 篇</span>
          </header>

          <ol class="entries">
            <li v-for="post in list" :key="post.slug">
              <RouterLink :to="`/post/${post.slug}`" class="entry">
                <time :datetime="post.date">{{ shortDate(post.date) }}</time>
                <span class="entry-main">
                  <strong>{{ post.title }}</strong>
                  <small v-if="post.subtitle">{{ post.subtitle }}</small>
                </span>
                <span class="entry-series">{{ post.category || '未分类' }}</span>
                <Icon name="arrow-right" :size="14" class="entry-arrow" />
              </RouterLink>
            </li>
          </ol>
        </section>
      </div>
      <p v-else :key="`empty-${activeKey}`" class="empty">这个系列还没有文章。</p>
    </Transition>
  </div>
</template>

<style scoped>
.archives-page {
  width: min(100%, 900px);
  margin: 0 auto;
  padding: 2.4rem 0 3.5rem;
}

.page-intro {
  max-width: 640px;
  padding: 1.8rem 0 2.5rem;
}

.page-label {
  color: var(--accent);
  font-family: var(--font-code);
  font-size: 0.65rem;
  font-weight: 700;
  letter-spacing: 0.14em;
}

.page-intro h1 {
  margin: 0.3rem 0 0.65rem;
  color: var(--text);
  font-family: var(--font-display);
  font-size: clamp(1.8rem, 4vw, 2.5rem);
  letter-spacing: -0.035em;
  line-height: 1.2;
}

.page-intro p {
  margin: 0;
  color: var(--text-muted);
  font-size: 0.92rem;
}

.filters {
  display: flex;
  flex-wrap: wrap;
  gap: 0.4rem 1.2rem;
  margin-bottom: 2.7rem;
  padding-bottom: 0.85rem;
  border-bottom: 1px solid var(--border);
}

.filters button {
  padding: 0;
  border: 0;
  background: transparent;
  color: var(--text-soft);
  cursor: pointer;
  font: inherit;
  font-family: var(--font-display);
  font-size: 0.78rem;
}

.filters button span {
  margin-left: 0.2rem;
  font-family: var(--font-code);
  font-size: 0.65rem;
}

.filters button:hover,
.filters button.active { color: var(--text); }
.filters button.active { text-decoration: underline; text-decoration-color: var(--accent); text-underline-offset: 0.45rem; }

.archive { display: flex; flex-direction: column; gap: 3rem; }

.year-head {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: 1rem;
  margin-bottom: 0.75rem;
}

.year-head h2 {
  margin: 0;
  color: var(--text);
  font-family: var(--font-display);
  font-size: 1.35rem;
}

.year-head span {
  color: var(--text-soft);
  font-family: var(--font-code);
  font-size: 0.68rem;
}

.entries {
  margin: 0;
  padding: 0;
  list-style: none;
  border-top: 1px solid var(--border);
}

.entry {
  display: grid;
  grid-template-columns: 68px minmax(0, 1fr) auto 18px;
  gap: 1rem;
  align-items: center;
  min-height: 66px;
  padding: 0.7rem 0.2rem;
  border-bottom: 1px solid var(--border);
}

.entry time {
  color: var(--text-soft);
  font-family: var(--font-code);
  font-size: 0.7rem;
}

.entry-main {
  display: flex;
  min-width: 0;
  flex-direction: column;
  gap: 0.12rem;
}

.entry-main strong {
  overflow: hidden;
  color: var(--text);
  font-family: var(--font-display);
  font-size: 0.9rem;
  font-weight: 500;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.entry-main small,
.entry-series {
  overflow: hidden;
  color: var(--text-soft);
  font-size: 0.72rem;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.entry-arrow {
  color: var(--text-soft);
  transition: color var(--transition), transform var(--transition);
}

.entry:hover .entry-main strong,
.entry:hover .entry-arrow { color: var(--accent); }
.entry:hover .entry-arrow { transform: translateX(3px); }

.empty { margin: 0; padding: 1.5rem 0; color: var(--text-soft); }
.fade-enter-active,
.fade-leave-active { transition: opacity 160ms ease; }
.fade-enter-from,
.fade-leave-to { opacity: 0; }

@media (max-width: 640px) {
  .archives-page { padding-top: 0.5rem; }
  .page-intro { padding: 1.8rem 0 2.2rem; }
  .entry { grid-template-columns: 56px minmax(0, 1fr) 16px; gap: 0.7rem; }
  .entry-series { display: none; }
}
</style>
