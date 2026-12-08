<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { site } from '@/site/profile'
import SocialLinks from '@/components/common/SocialLinks.vue'
import MarkdownRenderer from '@/components/post/MarkdownRenderer.vue'
import { ApiError, fetchPage } from '@/api/client'
import { useSeo } from '@/composables/useSeo'

/**
 * 关于页：
 *   - 标题与正文：GET /api/pages/about，后台「关于页」编辑
 *   - 副标题：站点资料 site.aboutSubtitle，后台「首页与资料」编辑
 *   - 还没写正文（404）时显示一段简短的默认欢迎语
 */

const md = ref('')
const fallbackMd = () => `## 你好 👋

我是 **${site.author}**，欢迎来到我的博客。

可以通过下方社交链接找到我。`
const title = ref('About')
const loading = ref(true)

onMounted(async () => {
  try {
    const page = await fetchPage('about')
    if (page.title) title.value = page.title
    md.value = page.contentMd?.trim() ? page.contentMd : fallbackMd()
  } catch (e) {
    // 404 = 站长还没写，使用 fallback；其它错误也走 fallback，避免页面挂掉
    md.value = fallbackMd()
    if (!(e instanceof ApiError) || e.status !== 404) {
      console.warn('failed to load /api/pages/about, using fallback', e)
    }
  } finally {
    loading.value = false
  }
})

useSeo(() => ({
  title: '关于',
  description: `关于 ${site.title} 与作者 ${site.author}。`,
}))
</script>

<template>
  <div class="about-page">
    <section class="head fade-up">
      <span class="page-label">ABOUT</span>
      <h1 class="title">{{ title }}</h1>
      <p v-if="site.aboutSubtitle" class="muted">{{ site.aboutSubtitle }}</p>
    </section>

    <article class="body fade-up">
      <p v-if="loading" class="loading">加载中…</p>
      <MarkdownRenderer v-else :source="md" />
    </article>

    <footer class="social-wrap fade-up">
      <div>
        <span class="social-kicker">CONTACT</span>
        <strong>保持联系</strong>
      </div>
      <SocialLinks />
    </footer>
  </div>
</template>

<style scoped>
.about-page {
  width: min(100%, 820px);
  margin: 0 auto;
  padding: 2.4rem 0 3.5rem;
}

.head {
  max-width: 640px;
  padding: 1.8rem 0 2.8rem;
}

.page-label,
.social-kicker {
  color: var(--accent);
  font-family: var(--font-code);
  font-size: 0.65rem;
  font-weight: 700;
  letter-spacing: 0.14em;
}

.title {
  font-family: var(--font-display);
  font-size: clamp(1.8rem, 4vw, 2.5rem);
  margin: 0.3rem 0 0.65rem;
  letter-spacing: -0.035em;
  line-height: 1.2;
}

.head .muted {
  margin: 0;
  font-size: 0.92rem;
  line-height: 1.75;
}

.body {
  padding: 2rem 0 2.6rem;
  border-top: 1px solid var(--border);
}

.body :deep(.markdown) {
  font-size: 1rem;
  line-height: 1.85;
}

.body :deep(.markdown .md-h2:first-child) { margin-top: 0; }
.loading { color: var(--text-soft); font-family: var(--font-display); }

.social-wrap {
  padding: 1.5rem 0 0;
  border-top: 1px solid var(--border);
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 1.5rem;
  flex-wrap: wrap;
}

.social-wrap > div {
  display: flex;
  flex-direction: column;
  gap: 0.2rem;
}

.social-wrap strong {
  font-family: var(--font-display);
  font-size: 0.9rem;
  color: var(--text);
}

@media (max-width: 640px) {
  .about-page { padding-top: 0.5rem; }
  .head { padding: 1.8rem 0 2.4rem; }
}
</style>
