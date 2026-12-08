<script setup lang="ts">
import { site } from '@/site/profile'
import SocialLinks from '@/components/common/SocialLinks.vue'
</script>

<template>
  <footer class="site-footer">
    <div class="container footer-inner">
      <SocialLinks />
      <p class="copy">
        © {{ new Date().getFullYear() }} {{ site.author }}<template v-if="site.footerNote"> · {{ site.footerNote }}</template>
      </p>
    </div>
  </footer>
</template>

<style scoped>
.site-footer {
  margin-top: 4rem;
  border-top: 1px solid var(--border);
  padding: 2rem 0 2.5rem;
}
.footer-inner {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 0.75rem;
}
.copy {
  margin: 0;
  font-family: var(--font-display);
  font-size: 0.85rem;
  color: var(--text-soft);
}
</style>
