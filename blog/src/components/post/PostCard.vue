<script setup lang="ts">
import { RouterLink } from 'vue-router'
import type { Post } from '@/types'
import { formatDate } from '@/utils/content'
import { Icon } from '@blog/common/components'

defineProps<{ post: Post; index?: number }>()
</script>

<template>
  <article class="post-card" :class="{ 'has-cover': !!post.coverImageUrl }">
    <RouterLink :to="`/post/${post.slug}`" class="card-link" :aria-label="post.title" />

    <!-- 封面 -->
    <div v-if="post.coverImageUrl" class="cover">
      <img decoding="async" :src="post.coverImageUrl" :alt="post.title" loading="lazy" />
      <span v-if="post.featured" class="featured-pill">
        <Icon name="thumb-up" :size="11" /> Featured
      </span>
    </div>

    <div class="card-body">
      <!-- 元信息：分类 + 日期 -->
      <header class="meta">
        <span v-if="post.category" class="cat">
          <Icon name="folder" :size="12" />
          {{ post.category }}
        </span>
        <span class="dot" v-if="post.category">·</span>
        <span class="date">{{ formatDate(post.updated || post.date) }}</span>
        <span class="dot">·</span>
        <span class="read"><Icon name="clock" :size="12" /> {{ post.readingTime }} min</span>
        <span v-if="!post.coverImageUrl && post.featured" class="featured-mini">FEATURED</span>
      </header>

      <!-- 主标题 -->
      <h3 class="title">
        <span v-if="typeof index === 'number'" class="num">{{ String(index + 1).padStart(2, '0') }}.</span>
        {{ post.title }}
      </h3>

      <!-- 副标题（可选） -->
      <p v-if="post.subtitle" class="subtitle">{{ post.subtitle }}</p>

      <!-- 描述 -->
      <p v-if="post.description" class="desc">{{ post.description }}</p>

      <!-- 标签 -->
      <footer v-if="post.tags?.length" class="tags">
        <RouterLink
          v-for="t in post.tags"
          :key="t"
          :to="`/tags/${encodeURIComponent(t)}`"
          class="tag"
          @click.stop
        >#{{ t }}</RouterLink>
      </footer>
    </div>
  </article>
</template>

<style scoped>
.post-card {
  position: relative;
  display: flex;
  flex-direction: column;
  background: var(--bg-elev);
  border: 1px solid var(--border);
  border-radius: var(--radius);
  overflow: hidden;
  transition: border-color var(--transition), transform var(--transition);
}
.post-card:hover {
  border-color: var(--border-strong);
  transform: translateY(-1px);
}

.card-link {
  position: absolute;
  inset: 0;
  z-index: 1;
}

/* 让 card 内的纯文字区域不拦截点击，标签 / featured pill 重启用 */
.card-body,
.meta,
.title,
.subtitle,
.desc {
  position: relative;
  z-index: 2;
  pointer-events: none;
}
.tags,
.tag,
.featured-pill {
  pointer-events: auto;
}
.cover {
  pointer-events: none;
}

/* ============== 封面 ============== */
.cover {
  position: relative;
  aspect-ratio: 16 / 8;
  background: var(--bg-soft);
  overflow: hidden;
}
.cover img {
  width: 100%;
  height: 100%;
  object-fit: cover;
  display: block;
  transition: transform 400ms ease;
}
.post-card:hover .cover img { transform: scale(1.03); }
.featured-pill {
  position: absolute;
  top: 0.65rem;
  left: 0.65rem;
  display: inline-flex;
  align-items: center;
  gap: 0.25rem;
  padding: 0.2rem 0.55rem;
  background: var(--accent);
  color: var(--on-accent);
  border-radius: 999px;
  font-family: var(--font-display);
  font-size: 0.68rem;
  font-weight: 700;
  letter-spacing: 0.04em;
  z-index: 3;
  pointer-events: auto;
}

/* ============== 主体 ============== */
.card-body {
  padding: 1rem 1.2rem 1.1rem;
  display: flex;
  flex-direction: column;
  gap: 0.55rem;
}
.meta {
  display: inline-flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 0.4rem;
  font-family: var(--font-display);
  font-size: 0.74rem;
  color: var(--text-soft);
}
.meta .cat {
  display: inline-flex;
  align-items: center;
  gap: 0.25rem;
  color: var(--accent);
  font-weight: 600;
}
.meta .dot { opacity: 0.5; }
.meta .read {
  display: inline-flex;
  align-items: center;
  gap: 0.2rem;
}
.meta .featured-mini {
  margin-left: auto;
  font-family: var(--font-display);
  font-size: 0.65rem;
  font-weight: 700;
  letter-spacing: 0.1em;
  padding: 0.05rem 0.45rem;
  border: 1px solid var(--accent);
  color: var(--accent);
  border-radius: 4px;
}

.title {
  margin: 0;
  font-family: var(--font-display);
  font-size: 1.15rem;
  font-weight: 700;
  line-height: 1.4;
  letter-spacing: -0.01em;
  color: var(--text);
  transition: color var(--transition);
}
.post-card:hover .title { color: var(--accent); }
.num {
  margin-right: 0.35rem;
  color: var(--accent);
  font-size: 0.85rem;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
}

.subtitle {
  margin: 0;
  font-family: var(--font-display);
  font-size: 0.92rem;
  color: var(--accent);
  font-weight: 500;
  line-height: 1.55;
}

.desc {
  margin: 0;
  font-family: var(--font-body);
  font-size: 0.86rem;
  line-height: 1.7;
  color: var(--text-muted);
  display: -webkit-box;
  -webkit-line-clamp: 2;
  -webkit-box-orient: vertical;
  overflow: hidden;
}

.tags {
  display: flex;
  flex-wrap: wrap;
  gap: 0.35rem;
  margin-top: 0.15rem;
}
.tag {
  font-family: var(--font-display);
  font-size: 0.72rem;
  color: var(--text-soft);
  padding: 0.05rem 0.5rem;
  border: 1px solid var(--border);
  border-radius: 999px;
  text-decoration: none;
  transition: all var(--transition);
}
.tag:hover {
  color: var(--accent);
  border-color: var(--accent);
}

@media (max-width: 720px) {
  .card-body { padding: 0.85rem 1rem 0.95rem; }
  .title { font-size: 1.05rem; }
}
</style>
