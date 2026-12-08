<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { setupAdmin } from '@/api/auth'
import { ApiError, formatApiError } from '@/api/http'
import { isUsable, useReadiness } from '@/composables/useReadiness'
import { useAuth } from '@/composables/useAuth'
import { Icon } from '@blog/common/components'
import { safeLocalPath } from '@blog/common'

/**
 * 初始化页：后端未就绪时由路由守卫跳转到这里。
 *
 *   无法连接后端             → 显示错误，自动重试
 *   scope=public            → 网关密钥未生效（后端没配 ADMIN_GATEWAY_KEY 或与 Caddy 注入的不一致）
 *   数据库未就绪             → 显示后端给出的原因，自动重试（后端每 10 秒自动重新初始化）
 *   没有管理员（setupAvailable）→ 创建第一个管理员，成功后进入「连接内容仓库」向导（可跳过）
 *   已就绪                   → 回到原页面
 */
const router = useRouter()
const route = useRoute()
const { state, refresh } = useReadiness()
const { signedIn } = useAuth()

const email = ref('')
const username = ref('')
const password = ref('')
const confirm = ref('')
const submitting = ref(false)
const error = ref('')
const fieldErrors = ref<Record<string, string[]>>({})

const result = computed(() => state.result)
const report = computed(() => (result.value?.kind === 'report' ? result.value.report : null))
const gatewayMissing = computed(() => report.value?.scope === 'public')
const failing = computed(() => report.value?.checks.filter((c) => !c.ok) ?? [])
const setupAvailable = computed(() => report.value?.scope === 'admin' && report.value.setupAvailable === true)
const databaseCheck = computed(() => report.value?.checks.find((c) => c.key === 'database'))

const CHECK_TITLES: Record<string, string> = {
  database: '数据库',
  admin: '管理员账户',
}

function goBack() {
  const target = safeLocalPath(route.query.redirect as string | undefined, '/admin')
  router.replace(target.startsWith('/setup') ? '/admin' : target)
}

async function check() {
  const r = await refresh()
  if (isUsable(r)) goBack()
}

// 需要等待的状态（连不上、数据库初始化中、网关未生效）每 5 秒自动重查；显示创建表单时不打扰输入
let timer: number | null = null
onMounted(() => {
  void check()
  timer = window.setInterval(() => {
    if (!setupAvailable.value && !submitting.value) void check()
  }, 5000)
})
onBeforeUnmount(() => {
  if (timer !== null) window.clearInterval(timer)
})

async function onSubmit() {
  if (submitting.value) return
  error.value = ''
  fieldErrors.value = {}
  if (password.value !== confirm.value) {
    error.value = '两次输入的密码不一致'
    return
  }
  submitting.value = true
  try {
    const user = await setupAdmin(email.value.trim(), username.value.trim(), password.value)
    signedIn(user)
    await refresh()
    // 第 2 步：连接内容仓库（可以跳过，之后在「内容仓库」页完成）
    router.replace({ path: '/admin/content', query: { welcome: '1' } })
  } catch (e) {
    if (e instanceof ApiError && e.fieldErrors) fieldErrors.value = e.fieldErrors
    error.value = formatApiError(e, '创建失败')
    if (e instanceof ApiError && e.code === 'setup.completed') await check()
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <main class="auth-page">
    <section class="head fade-up">
      <h1 class="title">初始化</h1>
      <p class="muted">后端还没有准备好，完成下面的步骤后即可使用管理后台。</p>
    </section>

    <hr class="hr-dashed" />

    <p v-if="!result" class="muted">正在检查后端状态…</p>

    <!-- 连不上后端 -->
    <div v-else-if="result.kind === 'unreachable'" class="panel glass">
      <h2><Icon name="info" :size="15" /> 无法连接后端</h2>
      <p>请确认后端容器（blog-api）正在运行，且管理后台容器与它在同一个 Docker 网络中。</p>
      <p class="dim">错误：{{ result.error }}</p>
      <button class="op" type="button" :disabled="state.checking" @click="check">重新检查</button>
    </div>

    <!-- 网关密钥未生效 -->
    <div v-else-if="gatewayMissing" class="panel glass">
      <h2><Icon name="info" :size="15" /> 内网网关密钥未生效</h2>
      <p>后端没有识别出这是内网管理后台的请求，所有后台接口都处于关闭状态。请检查：</p>
      <ol>
        <li>后端部署目录的 <code>.env</code> 设置了 <code>ADMIN_GATEWAY_KEY</code>（至少 32 个字符），并已执行 <code>docker compose up -d</code> 使其生效；</li>
        <li>管理后台是用同一个值部署的（部署脚本会从后端 <code>.env</code> 读取，改过密钥后重新运行后台流水线）。</li>
      </ol>
      <button class="op" type="button" :disabled="state.checking" @click="check">重新检查</button>
    </div>

    <template v-else-if="report">
      <ul class="checks">
        <li v-for="c in report.checks" :key="c.key" :class="{ ok: c.ok }">
          <Icon :name="c.ok ? 'check' : 'info'" :size="14" />
          <div>
            <strong>{{ CHECK_TITLES[c.key] ?? c.key }}</strong>
            <span>{{ c.ok ? '已就绪' : (c.detail ?? c.code) }}</span>
          </div>
        </li>
      </ul>

      <!-- 创建第一个管理员 -->
      <form v-if="setupAvailable" class="setup-form glass" @submit.prevent="onSubmit">
        <h2>创建第一个管理员</h2>
        <p class="muted">只能创建一次；之后新的管理员请在部署机用 <code>create-admin</code> 命令添加。</p>
        <div class="field">
          <label for="email">邮箱</label>
          <input id="email" v-model="email" type="email" autocomplete="email" required />
          <small v-if="fieldErrors.email" class="field-err">{{ fieldErrors.email[0] }}</small>
        </div>
        <div class="field">
          <label for="username">用户名（可选）</label>
          <input id="username" v-model="username" autocomplete="username" maxlength="80" placeholder="默认取邮箱 @ 前的部分" />
        </div>
        <div class="field">
          <label for="password">密码</label>
          <input id="password" v-model="password" type="password" autocomplete="new-password" minlength="8" maxlength="200" required />
          <small v-if="fieldErrors.password" class="field-err">{{ fieldErrors.password[0] }}</small>
        </div>
        <div class="field">
          <label for="confirm">确认密码</label>
          <input id="confirm" v-model="confirm" type="password" autocomplete="new-password" minlength="8" maxlength="200" required />
        </div>
        <p v-if="error" class="err"><Icon name="info" :size="13" /> {{ error }}</p>
        <button class="btn-primary" type="submit" :disabled="submitting">
          {{ submitting ? '创建中…' : '创建并进入后台' }}
        </button>
      </form>

      <div v-else-if="failing.length" class="panel glass">
        <p v-if="databaseCheck && !databaseCheck.ok">后端会每 10 秒自动重试数据库初始化，本页每 5 秒刷新一次。</p>
        <button class="op" type="button" :disabled="state.checking" @click="check">重新检查</button>
      </div>
    </template>

    <div v-else class="panel glass">
      <p>后端返回了无法识别的就绪状态。</p>
      <button class="op" type="button" @click="goBack">继续</button>
    </div>
  </main>
</template>

<style scoped>
/* 未登录页面（登录 / 初始化）：居中单栏，不使用后台侧栏布局 */
.auth-page {
  width: 100%;
  max-width: 600px;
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

.panel,
.setup-form {
  margin-top: 1rem;
  padding: 1.3rem 1.5rem;
  font-family: var(--font-display);
  font-size: 0.88rem;
  line-height: 1.7;
}
.panel h2,
.setup-form h2 {
  display: flex;
  align-items: center;
  gap: 0.4rem;
  margin: 0 0 0.5rem;
  font-size: 1.05rem;
}
.panel ol { padding-left: 1.2rem; margin: 0.4rem 0 1rem; }
.dim { color: var(--text-soft); font-size: 0.8rem; word-break: break-all; }

code {
  font-family: var(--font-code);
  background: var(--code-bg);
  padding: 0.05em 0.4em;
  border-radius: 3px;
  border: 1px solid var(--border);
}

.checks {
  list-style: none;
  margin: 1rem 0 0;
  padding: 0;
  display: flex;
  flex-direction: column;
  gap: 0.5rem;
  font-family: var(--font-display);
}
.checks li {
  display: flex;
  gap: 0.6rem;
  align-items: flex-start;
  padding: 0.65rem 0.9rem;
  border: 1px dashed var(--border-strong);
  border-radius: 6px;
  color: var(--danger);
}
.checks li.ok { color: var(--text-muted); }
.checks li > div { display: flex; flex-direction: column; gap: 0.1rem; }
.checks strong { color: var(--text); font-size: 0.88rem; }
.checks span { font-size: 0.8rem; }

.setup-form {
  display: flex;
  flex-direction: column;
  gap: 0.8rem;
}
.field {
  display: flex;
  flex-direction: column;
  gap: 0.35rem;
}
.field label {
  font-size: 0.78rem;
  color: var(--text-soft);
}
.field-err { color: var(--danger); font-size: 0.76rem; }
.btn-primary { align-self: flex-start; }
.err { margin: 0; display: inline-flex; align-items: center; gap: 0.35rem; font-size: 0.82rem; }

.auth-page .hr-dashed { margin: 0.2rem 0 1.4rem; }
.auth-page .head { padding: 0 0 1rem; }
.setup-form p { margin: 0; }
.panel p { margin: 0 0 0.6rem; }
</style>
