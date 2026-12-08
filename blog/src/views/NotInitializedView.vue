<script setup lang="ts">
import { computed } from 'vue'
import StatusPage from '@/components/layout/StatusPage.vue'
import { useSeo } from '@/composables/useSeo'
import type { ReadyCheck } from '@/composables/useBackendHealth'

/**
 * 后端在线但尚未完成初始化（GET /api/ready 返回 ready=false）。
 * 公网只拿到未通过的检查项名称，不含内部细节；具体处理在内网管理后台完成。
 */
const props = defineProps<{
  checks: ReadyCheck[]
}>()

const INTRO = '后端服务已经在线，但还有以下初始化步骤没有完成。请站长前往管理后台完成初始化，本页面会每 30 秒自动重新检查。'

const LABELS: Record<string, { title: string; hint: string }> = {
  database: { title: '数据库尚未初始化', hint: '服务正在连接数据库并执行初始化，通常会自动完成。' },
  admin: { title: '尚未创建管理员账户', hint: '需要在管理后台创建第一个管理员后，站点才会开放。' },
}

const items = computed(() =>
  props.checks.map((c) => ({
    key: c.key,
    ...(LABELS[c.key] ?? { title: `未完成：${c.key}`, hint: '' }),
  })),
)

useSeo(() => ({
  title: '站点尚未初始化',
  description: '站点正在初始化，请稍后访问。',
}))
</script>

<template>
  <StatusPage eyebrow="SETUP REQUIRED" title="站点尚未初始化" :intro="INTRO">
    <ul class="checks">
      <li v-for="item in items" :key="item.key">
        <span class="dot" aria-hidden="true" />
        <div>
          <strong>{{ item.title }}</strong>
          <p v-if="item.hint">{{ item.hint }}</p>
        </div>
      </li>
    </ul>
  </StatusPage>
</template>

<style scoped>
.checks {
  list-style: none;
  margin: 1.6rem 0 0;
  padding: 0;
  display: flex;
  flex-direction: column;
  gap: 0.8rem;
}

.checks li {
  display: flex;
  gap: 0.75rem;
  padding: 0.9rem 1rem;
  border: 1px dashed var(--border-strong, var(--border));
  border-radius: 8px;
}

.checks strong {
  font-family: var(--font-display);
  font-size: 0.95rem;
}

.checks p {
  margin: 0.25rem 0 0;
  font-size: 0.85rem;
  color: var(--text-soft, var(--text-muted));
}

.dot {
  flex: none;
  width: 8px;
  height: 8px;
  margin-top: 0.45rem;
  border-radius: 50%;
  background: var(--accent);
}
</style>
