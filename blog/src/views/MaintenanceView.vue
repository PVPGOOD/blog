<script setup lang="ts">
import { computed, onBeforeUnmount, ref } from 'vue'
import { site, blockHtml, pageText } from '@/site/profile'
import { Icon } from '@blog/common/components'
import { useSeo } from '@/composables/useSeo'
import StatusPage from '@/components/layout/StatusPage.vue'

const props = defineProps<{
  lastOnlineAt: Date | null
}>()

const now = ref(Date.now())
const clock = window.setInterval(() => { now.value = Date.now() }, 1000)
onBeforeUnmount(() => window.clearInterval(clock))

const onlineTimeText = computed(() => {
  if (!props.lastOnlineAt) return '暂无在线记录'
  return new Intl.DateTimeFormat('zh-CN', {
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
    hour12: false,
  }).format(props.lastOnlineAt)
})

const relativeOnlineText = computed(() => {
  if (!props.lastOnlineAt) return ''
  const seconds = Math.max(0, Math.floor((now.value - props.lastOnlineAt.getTime()) / 1000))
  if (seconds < 60) return `${seconds} 秒前`
  const minutes = Math.floor(seconds / 60)
  if (minutes < 60) return `${minutes} 分钟前`
  const hours = Math.floor(minutes / 60)
  if (hours < 24) return `${hours} 小时前`
  const days = Math.floor(hours / 24)
  if (days < 7) return `${days} 天前`
  const weeks = Math.floor(days / 7)
  if (weeks < 5) return `${weeks} 周前`
  const months = Math.floor(days / 30)
  if (months < 12) return `${months} 个月前`
  return `${Math.floor(days / 365)} 年前`
})

useSeo(() => ({
  title: pageText('maintenance').title,
  description: pageText('maintenance').intro,
}))
</script>

<template>
  <StatusPage eyebrow="SERVICE STATUS" :title="pageText('maintenance').title" :intro="pageText('maintenance').intro">
    <template #lead>
      <div class="contact-note rich-text" v-html="blockHtml('maintenance-contact')" />
      <div class="contact">
        <div>
          <span class="contact-label">联系</span>
          <p>{{ site.author }}</p>
        </div>
        <nav aria-label="联系方式">
          <a
            v-for="item in site.socialLinks"
            :key="item.name"
            :href="item.href"
            target="_blank"
            rel="noopener noreferrer"
            :aria-label="item.name"
            :title="item.name"
          >
            <Icon :name="item.icon" :size="16" />
          </a>
        </nav>
      </div>
    </template>

    <div class="status-line">
      <span class="status-dot" />
      <span>最后已知在线</span>
      <time>{{ onlineTimeText }}</time>
      <span v-if="relativeOnlineText" class="relative">{{ relativeOnlineText }}</span>
    </div>
  </StatusPage>
</template>

<style scoped>
.contact-label {
  color: var(--accent);
  font-family: var(--font-code);
  font-size: 0.64rem;
  font-weight: 700;
  letter-spacing: 0.14em;
}

.contact-note {
  margin: 0 0 1.3rem;
  color: var(--text-soft);
  font-size: 0.76rem;
}
.contact-note :deep(p) { margin: 0; }

.contact {
  margin-bottom: 2rem;
  display: flex;
  align-items: center;
  gap: 1.5rem;
}

.contact p {
  margin: 0.25rem 0 0;
  color: var(--text-soft);
  font-size: 0.76rem;
}

.contact nav { display: flex; gap: 0.9rem; }
.contact a { color: var(--text-soft); }
.contact a:hover { color: var(--accent); }

.status-line {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  margin-top: 1.5rem;
  color: var(--text-soft);
  font-family: var(--font-display);
  font-size: 0.72rem;
}

.status-line time { margin-left: 0.2rem; }
.status-line .relative {
  padding-left: 0.55rem;
  border-left: 1px solid var(--border-strong);
}
.status-dot {
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: var(--danger);
}
</style>
