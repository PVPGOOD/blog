<script setup lang="ts">
import { site } from '@/site/profile'
import { Icon } from '@blog/common/components'
</script>

<template>
  <ul class="social">
    <li v-for="link in site.socialLinks" :key="link.name">
      <a
        :href="link.href"
        :title="link.name"
        :aria-label="link.name"
        target="_blank"
        rel="noopener"
        class="social-link"
      >
        <Icon :name="link.icon" :size="18" />
      </a>
    </li>
  </ul>
</template>

<style scoped>
.social {
  list-style: none;
  margin: 0;
  padding: 0;
  display: flex;
  gap: 0.5rem;
  align-items: center;
}
.social-link {
  width: 34px;
  height: 34px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  border-radius: 50%;
  color: var(--text-muted);
  transition: all var(--transition);
}
.social-link:hover {
  color: var(--accent);
  background: var(--accent-soft);
  transform: translateY(-1px);
}
</style>
