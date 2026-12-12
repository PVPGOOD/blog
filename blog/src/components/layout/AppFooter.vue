<script setup lang="ts">
import { site } from '@/site/profile'
import SocialLinks from '@/components/common/SocialLinks.vue'
import { analyticsConsent, setAnalyticsConsent } from '@/composables/useAnalyticsConsent'
import { ref, watch } from 'vue'

const privacyOpen = ref(false)
const fingerprint = ref(analyticsConsent.value === 'cookie-or-fingerprint')
watch(analyticsConsent, (choice) => { fingerprint.value = choice === 'cookie-or-fingerprint' })

function rejectAnalytics() {
  fingerprint.value = false
  setAnalyticsConsent('off')
}
</script>

<template>
  <footer class="site-footer">
    <div class="container footer-inner">
      <SocialLinks />
      <div class="footer-meta">
        <span>© {{ new Date().getFullYear() }} {{ site.author }}</span>
        <button
          class="privacy-toggle"
          type="button"
          aria-controls="footer-privacy"
          :aria-expanded="privacyOpen"
          @click="privacyOpen = !privacyOpen"
        >Cookie 与隐私</button>
      </div>
      <p v-if="site.footerNote" class="footer-note">{{ site.footerNote }}</p>
      <div v-show="privacyOpen" id="footer-privacy" class="privacy">
        <dl class="privacy-info">
          <div>
            <dt>站点功能</dt>
            <dd>本地存储记住隐私选择、主题和阅读偏好。评论、留言及后台登录使用 Cookie；阅读无需这些 Cookie。</dd>
          </div>
          <div>
            <dt>可选统计 · 默认关闭</dt>
            <dd>同意后统计访问路径、来源和次数，用 30 天有效的 Cookie 去重。IP 和浏览器标识仅用于后台查看重复浏览，最近 7 天可查，过期定时清理。统计不用于广告或跨站追踪。</dd>
          </div>
        </dl>
        <label class="privacy-option">
          <input v-model="fingerprint" type="checkbox">
          <span>允许后备指纹：仅在 Cookie 不可用时发送摘要，用于当天去重。</span>
        </label>
        <div class="privacy-actions">
          <button type="button" @click="rejectAnalytics">仅使用站点功能</button>
          <button type="button" @click="setAnalyticsConsent(fingerprint ? 'cookie-or-fingerprint' : 'cookie')">允许所选统计</button>
        </div>
        <p class="privacy-status" role="status">{{ analyticsConsent === 'off' ? '统计已关闭' : analyticsConsent === 'cookie' ? '已允许 Cookie 统计' : '已允许 Cookie 和后备指纹' }}</p>
      </div>
    </div>
  </footer>
</template>

<style scoped>
.site-footer {
  margin-top: 4rem;
  border-top: 1px solid var(--border);
  padding: 1.4rem 0 1.75rem;
}
.footer-inner {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 0.55rem;
}
.footer-meta {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  justify-content: center;
  gap: 0.25rem 0.7rem;
}
.footer-meta, .footer-note {
  margin: 0;
  font-family: var(--font-display);
  font-size: 0.82rem;
  color: var(--text-soft);
}
.privacy-toggle {
  border: 0;
  border-inline-start: 1px solid var(--border-strong);
  padding: 0 0 0 0.7rem;
  background: none;
  color: inherit;
  font: inherit;
  cursor: pointer;
}
.privacy-toggle:hover, .privacy-toggle[aria-expanded='true'] { color: var(--text); }
.privacy-toggle:focus-visible { outline: 2px solid var(--accent); outline-offset: 3px; }
.privacy {
  width: min(100%, 36rem);
  margin-top: 0.65rem;
  padding: 0.95rem 1rem;
  border: 1px solid var(--border);
  border-radius: 0.5rem;
  background: var(--bg-soft);
  color: var(--text-muted);
  font-size: 0.85rem;
  line-height: 1.65;
}
.privacy-info { margin: 0; }
.privacy-info > div + div { margin-top: 0.65rem; }
.privacy-info dt { color: var(--text); font-weight: 600; }
.privacy-info dd { margin: 0.1rem 0 0; }
.privacy-option {
  display: flex;
  align-items: baseline;
  gap: 0.45rem;
  margin-top: 0.85rem;
}
.privacy-option input { margin: 0; accent-color: var(--accent); }
.privacy-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 0.45rem;
  margin-top: 0.6rem;
}
.privacy-actions button {
  padding: 0.3rem 0.65rem;
  border: 1px solid var(--border);
  border-radius: 0.35rem;
  background: transparent;
  color: inherit;
  cursor: pointer;
  font: inherit;
}
.privacy-actions button:hover { color: var(--text); border-color: var(--border-strong); }
.privacy-status { margin: 0.4rem 0 0; font-size: 0.78rem; color: var(--text-soft); }
</style>
