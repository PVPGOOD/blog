<script setup lang="ts">
import { computed, onUnmounted, ref, watch } from 'vue'
import { RouterLink } from 'vue-router'
import { formatDate, formatDateTime } from '@/utils/content'
import { Icon } from '@blog/common/components'
import { safeImageSrc, type PreviewPost } from '@blog/common'
import MarkdownRenderer from '@/components/post/MarkdownRenderer.vue'
import Toc from '@/components/post/Toc.vue'
import Comments from '@/components/comment/Comments.vue'
import { usePostView } from './PostView'
import { site, blockHtml, pageText } from '@/site/profile'
import { previewMediaUrl } from '@/utils/previewMedia'

const bodyEl = ref<HTMLElement | null>(null)
const currentYear = new Date().getFullYear()
const props = defineProps<{ previewPost?: PreviewPost; previewOrigin?: string }>()

const {
  post, loading, loadError,
  prev, next,
  settings,
  items, activeId, scrollTo,
  progress,
} = usePostView(bodyEl, props.previewPost ? () => props.previewPost : undefined)

const cover = computed(() => {
  const url = post.value?.coverImageUrl
  if (!props.previewOrigin || !url) return url
  return safeImageSrc(props.previewPost?.imageSources?.[url] ?? previewMediaUrl(url, props.previewOrigin))
})

watch(
  () => settings.readingStyle,
  (style) => { document.documentElement.dataset.articleReadingStyle = style },
  { immediate: true }
)

onUnmounted(() => {
  delete document.documentElement.dataset.articleReadingStyle
})
</script>

<template>
  <article
    v-if="post"
    class="post reader-scope fade-up"
    :data-reading-style="settings.readingStyle"
  >
      <div class="post-narrow">
        <RouterLink to="/posts" class="back">
          <Icon name="arrow-left" :size="14" /> 所有文章
        </RouterLink>

        <header class="post-head">
          <div v-if="post.category || post.featured" class="kicker">
            <RouterLink
              v-if="post.category"
              :to="`/categories/${encodeURIComponent(post.category)}`"
              class="category"
            >
              <Icon name="folder" :size="13" />
              {{ post.category }}
            </RouterLink>
            <span v-if="post.featured" class="badge">FEATURED</span>
          </div>

          <h1 class="post-title">{{ post.title }}</h1>
          <p v-if="post.subtitle" class="post-subtitle">{{ post.subtitle }}</p>
          <!-- 自动截取的摘要就是正文开头，这里不重复显示 -->
          <p v-if="post.description && !post.descriptionIsExcerpt" class="post-desc">{{ post.description }}</p>

          <div class="post-meta">
            <span class="meta" title="发布日期">
              <Icon name="calendar" :size="14" />
              {{ formatDate(post.date) }}
            </span>
            <span v-if="post.created" class="meta">
              <span class="dot-sep">·</span>
              创建于 <time :datetime="post.created">{{ formatDateTime(post.created) }}</time>
            </span>
            <span v-if="post.updated" class="meta">
              <span class="dot-sep">·</span>
              最后修改 <time :datetime="post.updated">{{ formatDateTime(post.updated) }}</time>
            </span>
            <span class="meta">
              <span class="dot-sep">·</span>
              <Icon name="clock" :size="14" />
              约 {{ post.readingTime }} 分钟
            </span>
            <span v-if="typeof post.viewCount === 'number'" class="meta">
              <span class="dot-sep">·</span>
              {{ post.viewCount }} 次浏览
            </span>
          </div>

          <div v-if="post.tags?.length" class="tags">
            <RouterLink
              v-for="t in post.tags"
              :key="t"
              :to="`/tags/${encodeURIComponent(t)}`"
              class="tag"
            >#{{ t }}</RouterLink>
          </div>
        </header>

        <Toc
          v-if="settings.tocMode !== 'hidden' && items.length"
          :key="post.slug"
          :mode="settings.tocMode"
          :items="items"
          :active-id="activeId"
          :progress="progress"
          @jump="scrollTo"
        />

        <figure v-if="cover" class="post-cover">
          <img decoding="async" :src="cover" :alt="post.title" :referrerpolicy="previewPost ? 'no-referrer' : undefined" />
        </figure>

        <hr class="hr-dashed" />

        <div ref="bodyEl">
          <MarkdownRenderer class="article-body" :source="post.content" :preview-origin="previewOrigin"
            :preview-images="previewPost?.imageSources" />
        </div>

        <footer class="post-foot">
          <div class="foot-left">
            <span class="foot-title">{{ pageText('post-thanks').title }}</span>
            <span v-if="pageText('post-thanks').intro" class="foot-sub">{{ pageText('post-thanks').intro }}</span>
          </div>
          <div class="foot-tags">
            <RouterLink
              v-for="t in post.tags"
              :key="t"
              :to="`/tags/${encodeURIComponent(t)}`"
              class="tag"
            >#{{ t }}</RouterLink>
          </div>
        </footer>

        <section class="article-rights" aria-label="文章版权协议">
          <div class="rights-head">
            <span class="rights-label">文章协议</span>
            <span>© {{ currentYear }} {{ site.author }} · 保留所有权利</span>
          </div>
          <div class="rich-text" v-html="blockHtml('post-license')" />
        </section>

        <nav v-if="prev || next" class="prev-next" :class="{ single: !prev || !next }" aria-label="上下篇">
          <RouterLink v-if="prev" :to="`/post/${prev.slug}`" class="pn prev">
            <span class="pn-label">
              <Icon name="arrow-left" :size="14" /> 上一篇
            </span>
            <span class="pn-title">{{ prev.title }}</span>
          </RouterLink>

          <RouterLink v-if="next" :to="`/post/${next.slug}`" class="pn next">
            <span class="pn-label">
              下一篇 <Icon name="arrow-right" :size="14" />
            </span>
            <span class="pn-title">{{ next.title }}</span>
          </RouterLink>
        </nav>

        <template v-if="site.commentsEnabled && !previewPost">
          <div class="discussion-divider" aria-hidden="true">
            <span>DISCUSSION</span>
          </div>
          <Comments :slug="post.slug" />
        </template>
      </div>
  </article>

  <div v-else-if="loading" class="not-found glass">
    <p class="loading-tip">加载文章中…</p>
  </div>

  <div v-else class="not-found glass">
    <h1>404</h1>
    <p>{{ loadError || '找不到这篇文章。' }}</p>
    <RouterLink to="/posts" class="back-link">返回文章列表</RouterLink>
  </div>
</template>

<style scoped src="./PostView.css"></style>
