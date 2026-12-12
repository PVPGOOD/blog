<script setup lang="ts">
import { site } from '@/site/profile'
import GuestbookView from './GuestbookView.vue'
import NotFoundView from './NotFoundView.vue'
</script>

<template>
  <GuestbookView v-if="site.guestbookEnabled" />
  <NotFoundView v-else-if="site.guestbookEnabled === false" />
</template>
