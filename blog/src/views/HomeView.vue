<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink } from 'vue-router'
import { site } from '@/site/profile'
import { Icon } from '@blog/common/components'
import { useHome } from './HomeView'
import { useSeo } from '@/composables/useSeo'

const { latestPosts } = useHome()
const heroTitle = computed(() => site.heroTitle.trim())
const heroSubtitle = computed(() => site.heroSubtitle.trim())

useSeo(() => ({
  title: '',
  description: site.description,
}))
</script>

<template>
  <div class="home-shell">
    <section v-if="heroTitle || heroSubtitle" class="intro fade-up">
      <h1 v-if="heroTitle" class="intro-line">{{ heroTitle }}</h1>
      <p v-if="heroSubtitle" class="intro-note">{{ heroSubtitle }}</p>
      <nav class="intro-links" aria-label="快捷入口">
        <RouterLink to="/posts">所有文章</RouterLink>
        <RouterLink to="/about">关于我</RouterLink>
        <span v-if="site.socialLinks.length" class="link-divider" aria-hidden="true" />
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
      <header class="section-head">
        <component :is="heroTitle ? 'h2' : 'h1'" class="section-title">最近文章</component>
        <RouterLink to="/posts" class="section-more">
          查看全部 <Icon name="arrow-right" :size="13" />
        </RouterLink>
      </header>

      <ul v-if="latestPosts.length" class="recent-list">
        <li v-for="post in latestPosts" :key="post.slug">
          <RouterLink :to="`/post/${post.slug}`" class="recent-post">
            <component :is="heroTitle ? 'h3' : 'h2'" class="recent-post-title">{{ post.title }}</component>
            <time :datetime="post.date">{{ post.date }}</time>
            <p v-if="post.preview" class="recent-post-summary">{{ post.preview }}</p>
          </RouterLink>
        </li>
      </ul>
      <p v-else class="empty">还没有文章，先从一个系列开始。</p>
    </section>
  </div>
</template>

<style scoped src="./HomeView.css"></style>
