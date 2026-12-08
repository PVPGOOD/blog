<script setup lang="ts">
import { RouterLink } from 'vue-router'
import { site } from '@/site/profile'
import { Icon } from '@blog/common/components'
import { useHome } from './HomeView'
import { useSeo } from '@/composables/useSeo'
import { shortDate } from '@blog/common'

const { seriesEntries, leadPost, morePosts } = useHome()

useSeo(() => ({
  title: '',
  description: site.description,
}))
</script>

<template>
  <div class="home-shell">
    <section class="intro fade-up">
      <!-- 首页唯一的 h1：站点标语；各区块标题为 h2，文章标题为 h3 -->
      <h1 class="intro-line">{{ site.heroTitle }}</h1>
      <p v-if="site.heroSubtitle" class="intro-note">{{ site.heroSubtitle }}</p>
      <nav class="intro-links" aria-label="快捷入口">
        <RouterLink to="/posts">所有文章</RouterLink>
        <RouterLink to="/categories">浏览系列</RouterLink>
        <RouterLink to="/about">关于我</RouterLink>
        <span class="link-divider" aria-hidden="true" />
        <a
          v-for="item in site.socialLinks"
          :key="item.name"
          :href="item.href"
          target="_blank"
          rel="noopener noreferrer"
          class="social-link"
          :aria-label="item.name"
          :title="item.name"
        >
          <Icon :name="item.icon" :size="14" />
        </a>
      </nav>
    </section>

    <section class="home-section fade-up">
      <header class="section-head compact">
        <div>
          <span class="section-label">WRITING</span>
          <h2>最近文章</h2>
        </div>
        <RouterLink to="/posts" class="section-more">
          查看全部 <Icon name="arrow-right" :size="13" />
        </RouterLink>
      </header>

      <div v-if="leadPost" class="posts-layout" :class="{ solo: !morePosts.length }">
        <RouterLink :to="`/post/${leadPost.slug}`" class="lead-post">
          <figure v-if="leadPost.coverImageUrl" class="lead-cover">
            <img :src="leadPost.coverImageUrl" :alt="leadPost.title" loading="eager" />
          </figure>
          <div class="lead-copy">
            <div class="post-meta">
              <span>{{ leadPost.category || '未分类' }}</span>
              <time :datetime="leadPost.date">{{ shortDate(leadPost.date) }}</time>
              <span>{{ leadPost.readingTime }} min</span>
            </div>
            <h3>{{ leadPost.title }}</h3>
            <p v-if="leadPost.description">{{ leadPost.description }}</p>
            <span class="read-more">阅读全文 <Icon name="arrow-right" :size="13" /></span>
          </div>
        </RouterLink>

        <aside v-if="morePosts.length" class="more-posts" aria-label="更多近期文章">
          <RouterLink
            v-for="post in morePosts"
            :key="post.slug"
            :to="`/post/${post.slug}`"
            class="more-row"
            :class="{ 'no-cover': !post.coverImageUrl }"
          >
            <figure v-if="post.coverImageUrl" class="more-cover">
              <img :src="post.coverImageUrl" :alt="post.title" loading="lazy" />
            </figure>
            <div class="more-copy">
              <span>{{ post.category || '未分类' }} · {{ shortDate(post.date) }}</span>
              <h3 class="more-title">{{ post.title }}</h3>
            </div>
          </RouterLink>
        </aside>
      </div>
      <p v-else class="empty">还没有文章，先从一个系列开始。</p>
    </section>

    <section class="home-section fade-up">
      <header class="section-head">
        <div>
          <span class="section-label">SERIES</span>
          <h2>{{ site.seriesTitle }}</h2>
        </div>
        <p v-if="site.seriesSubtitle">{{ site.seriesSubtitle }}</p>
      </header>

      <div class="series-list">
        <!-- 还没有文章的系列不加链接：分类页没有文章时是 404，避免站内死链 -->
        <component
          :is="item.count ? RouterLink : 'div'"
          v-for="item in seriesEntries"
          :key="item.key"
          v-bind="item.count ? { to: `/categories/${encodeURIComponent(item.key)}` } : {}"
          class="series-row"
          :class="{ 'is-empty': !item.count }"
        >
          <span class="series-name">{{ item.name }}</span>
          <span class="series-desc">{{ item.description }}</span>
          <span class="series-count">{{ item.count ? `${item.count} 篇` : '待续' }}</span>
          <Icon v-if="item.count" name="arrow-right" :size="14" class="series-arrow" />
          <span v-else class="series-arrow" aria-hidden="true" />
        </component>
      </div>
    </section>
  </div>
</template>

<style scoped src="./HomeView.css"></style>
