<script setup lang="ts">
import { RouterLink, useRoute } from 'vue-router'
import { Icon } from '@blog/common/components'
import { useSeo } from '@/composables/useSeo'
import { pageText } from '@/site/profile'

const route = useRoute()

useSeo(() => ({
  title: pageText('not-found').title,
  description: pageText('not-found').seoDescription ?? pageText('not-found').intro,
}))
</script>

<template>
  <section class="not-found">
    <span class="eyebrow">ERROR 404</span>
    <h1>{{ pageText('not-found').title }}</h1>
    <p v-if="pageText('not-found').intro">{{ pageText('not-found').intro }}</p>
    <code>{{ route.fullPath }}</code>

    <nav aria-label="返回网站">
      <RouterLink to="/" class="primary">
        返回首页 <Icon name="arrow-right" :size="14" />
      </RouterLink>
      <RouterLink to="/posts">浏览文章</RouterLink>
    </nav>
  </section>
</template>

<style scoped>
.not-found {
  min-height: calc(100vh - 72px);
  padding: clamp(5rem, 15vh, 9rem) 0 4rem;
}

.eyebrow {
  color: var(--accent);
  font-family: var(--font-code);
  font-size: 0.65rem;
  font-weight: 700;
  letter-spacing: 0.14em;
}

h1 {
  max-width: 12ch;
  margin: 0.55rem 0 1rem;
  color: var(--text);
  font-family: var(--font-display);
  font-size: clamp(2.4rem, 7vw, 4.5rem);
  line-height: 1.12;
  letter-spacing: -0.045em;
}

p {
  max-width: 40ch;
  margin: 0;
  color: var(--text-muted);
  font-size: 0.92rem;
  line-height: 1.8;
}

code {
  display: block;
  max-width: 100%;
  margin-top: 1rem;
  overflow: hidden;
  color: var(--text-soft);
  font-family: var(--font-code);
  font-size: 0.7rem;
  text-overflow: ellipsis;
  white-space: nowrap;
}

nav {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 0.8rem 1.25rem;
  margin-top: 2rem;
}

nav a {
  color: var(--text-muted);
  font-family: var(--font-display);
  font-size: 0.8rem;
}

nav a:hover { color: var(--accent); }

.primary {
  min-height: 42px;
  padding: 0 1rem;
  display: inline-flex;
  align-items: center;
  gap: 0.4rem;
  border: 1px solid var(--border-strong);
  border-radius: 999px;
  color: var(--text);
}
</style>
