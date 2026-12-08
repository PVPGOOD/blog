<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink, useRoute } from 'vue-router'
import { getAllTags, getPostsByTag } from '@/posts/data'
import PostCard from '@/components/post/PostCard.vue'
import { Icon } from '@blog/common/components'
import { useSeo } from '@/composables/useSeo'
import { pageText } from '@/site/profile'
import { safeDecode } from '@blog/common'

const route = useRoute()
const tags = computed(() => getAllTags())
const currentTag = computed(() => (route.params.name as string) || '')
const currentTagDecoded = computed(() => safeDecode(currentTag.value))
const taggedPosts = computed(() =>
  currentTag.value ? getPostsByTag(currentTagDecoded.value) : []
)

useSeo(() => {
  if (currentTag.value) {
    const name = currentTagDecoded.value
    return {
      title: `${pageText('tags').title}：#${name}`,
      description: `带标签「${name}」的文章，共 ${taggedPosts.value.length} 篇。`,
    }
  }
  return {
    title: pageText('tags').title,
    description: pageText('tags').seoDescription ?? pageText('tags').intro,
  }
})
</script>

<template>
  <div class="tags-page">
    <template v-if="!currentTag">
      <header class="page-intro fade-up">
        <span class="page-label">TAGS</span>
        <h1>{{ pageText('tags').title }}</h1>
        <p v-if="pageText('tags').intro">{{ pageText('tags').intro }}</p>
      </header>

      <nav v-if="tags.length" class="tag-index fade-up" aria-label="文章标签">
        <RouterLink
          v-for="tag in tags"
          :key="tag.name"
          :to="`/tags/${encodeURIComponent(tag.name)}`"
          class="tag-row"
        >
          <span class="tag-name">{{ tag.name }}</span>
          <span class="tag-count">{{ tag.count }} 篇文章</span>
          <Icon name="arrow-right" :size="14" class="tag-arrow" />
        </RouterLink>
      </nav>
      <p v-else class="empty">文章还没有标签。</p>
    </template>

    <template v-else>
      <header class="tag-detail fade-up">
        <RouterLink to="/tags" class="back">
          <Icon name="arrow-left" :size="14" /> 所有标签
        </RouterLink>
        <span class="page-label">TAG</span>
        <h1>{{ currentTagDecoded }}</h1>
        <p>{{ taggedPosts.length }} 篇文章使用了这个标签。</p>
      </header>

      <div v-if="taggedPosts.length" class="post-list fade-up">
        <PostCard
          v-for="(post, index) in taggedPosts"
          :key="post.slug"
          :post="post"
          :index="index"
        />
      </div>
      <p v-else class="empty">这个标签下还没有文章。</p>
    </template>
  </div>
</template>

<style scoped>
.tags-page {
  width: min(100%, 900px);
  margin: 0 auto;
  padding: 2.4rem 0 3.5rem;
}

.page-intro,
.tag-detail {
  max-width: 640px;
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
.tag-detail h1 {
  margin: 0.3rem 0 0.65rem;
  color: var(--text);
  font-family: var(--font-display);
  font-size: clamp(1.8rem, 4vw, 2.5rem);
  letter-spacing: -0.035em;
  line-height: 1.2;
}

.page-intro p,
.tag-detail p {
  margin: 0;
  color: var(--text-muted);
  font-size: 0.92rem;
  line-height: 1.75;
}

.tag-index {
  display: flex;
  flex-wrap: wrap;
  gap: 0.65rem;
}

.tag-row {
  display: inline-flex;
  align-items: center;
  gap: 0.65rem;
  min-height: 42px;
  padding: 0.55rem 0.85rem;
  border: 1px solid var(--border);
  border-radius: 999px;
  background: transparent;
  transition: color var(--transition), border-color var(--transition), background var(--transition);
}

.tag-name {
  color: var(--text);
  font-family: var(--font-display);
  font-size: 1rem;
  font-weight: 600;
}

.tag-name::before {
  margin-right: 0.5rem;
  color: var(--text-soft);
  content: '#';
  font-weight: 400;
}

.tag-count {
  color: var(--text-soft);
  font-family: var(--font-code);
  font-size: 0.7rem;
}

.tag-count::before {
  margin-right: 0.35rem;
  color: var(--border-strong);
  content: '·';
}

.tag-arrow {
  color: var(--text-soft);
  transition: color var(--transition), transform var(--transition);
}

.tag-arrow { display: none; }
.tag-row:hover {
  border-color: var(--accent);
  background: var(--accent-soft);
}
.tag-row:hover .tag-name { color: var(--accent); }

.back {
  display: inline-flex;
  align-items: center;
  gap: 0.3rem;
  margin-bottom: 2rem;
  color: var(--text-soft);
  font-family: var(--font-display);
  font-size: 0.78rem;
}

.post-list { display: grid; gap: 1rem; }
.empty { margin: 0; padding: 1.5rem 0; color: var(--text-soft); }

@media (max-width: 640px) {
  .tags-page { padding-top: 0.5rem; }
  .page-intro,
  .tag-detail { padding: 1.8rem 0 2.4rem; }
}
</style>
