<script setup lang="ts">
import { theme, toggleTheme } from '@/composables/useThemes'
import { Icon } from '@blog/common/components'
</script>

<template>
  <button
    class="theme-toggle btn-icon"
    :title="theme === 'dark' ? '切换到浅色' : '切换到深色'"
    :aria-label="theme === 'dark' ? '切换到浅色' : '切换到深色'"
    @click="toggleTheme"
  >
    <Icon :name="theme === 'dark' ? 'sun' : 'moon'" />
  </button>
</template>

<style scoped>
.theme-toggle {
  position: relative;
}
</style>
