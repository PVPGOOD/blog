<script setup lang="ts">
import { ref } from 'vue'
import { useRouter } from 'vue-router'
import { useAuth } from '@/composables/useAuth'
import { Icon } from '@blog/common/components'
import { safeLocalPath } from '@blog/common'

const router = useRouter()
const { login, state } = useAuth()

const email = ref('')
const password = ref('')
// 只记住「是否勾选」本身，方便下次登录；账号密码不做任何保存
const REMEMBER_KEY = 'blog-dashboard-remember-me'
const rememberMe = ref(readRemember())
function readRemember(): boolean {
  try { return localStorage.getItem(REMEMBER_KEY) === '1' } catch { return false }
}
const submitting = ref(false)
const localError = ref('')

async function onSubmit() {
  if (submitting.value) return
  localError.value = ''
  submitting.value = true
  try {
    await login(email.value.trim(), password.value, rememberMe.value)
    try { localStorage.setItem(REMEMBER_KEY, rememberMe.value ? '1' : '0') } catch { /* 隐私模式等 */ }
    // 仅允许站内相对路径，避免 open redirect
    const raw = router.currentRoute.value.query.redirect as string | undefined
    const redirect = safeLocalPath(raw, '/admin')
    router.replace(redirect)
  } catch (e) {
    localError.value = state.error || (e as Error).message || '登录失败'
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <main class="auth-page">
    <section class="head fade-up">
      <h1 class="title">Sign in</h1>
      <p class="muted">登录以管理文章与评论。</p>
    </section>

    <hr class="hr-dashed" />

    <form class="login-form glass" @submit.prevent="onSubmit">
      <div class="field">
        <label for="email">邮箱</label>
        <input
          id="email"
          v-model="email"
          type="email"
          autocomplete="email"
          placeholder="you@example.com"
          required
        />
      </div>
      <div class="field">
        <label for="password">密码</label>
        <input
          id="password"
          v-model="password"
          type="password"
          autocomplete="current-password"
          placeholder="至少 8 位"
          minlength="8"
          required
        />
      </div>

      <label class="remember">
        <input v-model="rememberMe" type="checkbox" />
        <span>记住我</span>
        <small>30 天内保持登录，不保存密码</small>
      </label>

      <p v-if="localError" class="err">
        <Icon name="info" :size="13" /> {{ localError }}
      </p>

      <button class="btn-primary" type="submit" :disabled="submitting">
        <span v-if="!submitting">登录</span>
        <span v-else>登录中…</span>
      </button>
      <p class="hint">
        首次使用会自动进入初始化页面创建管理员。
      </p>
    </form>
  </main>
</template>

<style scoped>
/* 未登录页面（登录 / 初始化）：居中单栏，不使用后台侧栏布局 */
.auth-page {
  width: 100%;
  max-width: 460px;
  margin: 0 auto;
  padding: clamp(2rem, 8vh, 5rem) 1.5rem 4rem;
}
.title { font-size: 2rem; margin: 0 0 0.25rem; position: relative; }
.title::before {
  content: '';
  position: absolute;
  left: 0;
  top: 0.25em;
  bottom: 0.25em;
  width: 3px;
  background: var(--accent);
  border-radius: 3px;
}

.login-form {
  margin-top: 1rem;
  padding: 1.5rem 1.7rem;
  display: flex;
  flex-direction: column;
  gap: 0.9rem;
}
.field {
  display: flex;
  flex-direction: column;
  gap: 0.35rem;
  font-family: var(--font-display);
}
.field label {
  font-size: 0.78rem;
  color: var(--text-soft);
  letter-spacing: 0.02em;
}
.btn-primary { align-self: flex-start; }
.err { margin: 0; display: inline-flex; align-items: center; gap: 0.35rem; font-size: 0.82rem; }
.hint {
  margin: 0.5rem 0 0;
  font-family: var(--font-display);
  font-size: 0.74rem;
  color: var(--text-soft);
}
.hint code {
  font-family: var(--font-code);
  background: var(--code-bg);
  padding: 0.05em 0.4em;
  border-radius: 3px;
  border: 1px solid var(--border);
}

.remember {
  display: flex;
  align-items: center;
  gap: 0.45rem;
  font-family: var(--font-display);
  font-size: 0.84rem;
  color: var(--text);
  cursor: pointer;
  user-select: none;
}
.remember input {
  width: 15px;
  height: 15px;
  margin: 0;
  accent-color: var(--accent);
  cursor: pointer;
}
.remember small {
  color: var(--text-soft);
  font-size: 0.74rem;
}

.auth-page .hr-dashed { margin: 0.2rem 0 1.4rem; }
.auth-page .head { padding: 0 0 1rem; }
</style>
