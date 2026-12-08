<script setup lang="ts">
import { site } from '@/site/profile'

/**
 * 整页状态页（维护中、站点未初始化等）：顶栏 + 眉标 + 大标题 + 说明，页面特有的内容放插槽。
 *   lead    眉标之前（维护页的联系方式）
 *   default 说明之后（最后在线时间、未完成的初始化步骤）
 */
defineProps<{
  eyebrow: string
  title: string
  intro: string
}>()
</script>

<template>
  <main class="status-page">
    <header class="brand">
      <img :src="site.avatar" alt="" />
      <span>{{ site.title }}</span>
    </header>

    <section class="message" role="status" aria-live="polite">
      <slot name="lead" />
      <span class="eyebrow">{{ eyebrow }}</span>
      <h1>{{ title }}</h1>
      <p class="intro">{{ intro }}</p>
      <slot />
    </section>
  </main>
</template>

<style scoped>
.status-page {
  width: min(100% - 3rem, 900px);
  min-height: 100vh;
  margin: 0 auto;
  display: flex;
  flex-direction: column;
  color: var(--text);
}

.brand {
  height: 72px;
  display: flex;
  align-items: center;
  gap: 0.65rem;
  border-bottom: 1px solid var(--border);
  font-family: var(--font-display);
  font-size: 0.9rem;
  font-weight: 600;
}

.brand img {
  width: 30px;
  height: 30px;
  border-radius: 50%;
  object-fit: cover;
}

.message {
  max-width: 680px;
  padding: clamp(5rem, 14vh, 9rem) 0 5rem;
}

.eyebrow {
  color: var(--accent);
  font-family: var(--font-code);
  font-size: 0.64rem;
  font-weight: 700;
  letter-spacing: 0.14em;
}

h1 {
  max-width: 14ch;
  margin: 0.6rem 0 1rem;
  font-family: var(--font-display);
  font-size: clamp(2.4rem, 7vw, 4.6rem);
  line-height: 1.12;
  letter-spacing: -0.045em;
}

.intro {
  max-width: 48ch;
  margin: 0;
  color: var(--text-muted);
  font-size: 0.95rem;
  line-height: 1.8;
}

@media (max-width: 640px) {
  .status-page { width: min(100% - 2rem, 900px); }
  .brand { height: 62px; }
  .message { padding-top: 5rem; }
}
</style>
