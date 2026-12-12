<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { applyRepositoryTemplate, connectContentRepository, disconnectContentRepository, fetchContentRepository, fetchSyncRuns, GITHUB_REPOSITORY_URL, repairRepositoryWebhook, replaceRepositoryToken, syncContentNow, type ConnectRepositoryResult, type ContentRepository, type SyncRun, type SyncTrigger } from '@/api/content'
import { ApiError, formatApiError } from '@/api/http'
import { Icon } from '@blog/common/components'

/**
 * 内容仓库：推送后由博客后端从 Gitea 或 GitHub 同步。
 *
 *   未连接 → 选择平台与令牌 → 选择仓库与分支 → 确认并同步
 *   已连接 → 仓库信息、克隆地址、Webhook 状态、立即同步、维护操作（修复 Webhook / 补充模板 / 更换令牌 / 断开）、同步记录
 *
 * ?welcome=1：从初始化页创建管理员后进入，作为初始化的第 2 步（可跳过）。
 */
const route = useRoute()
const router = useRouter()
const welcome = computed(() => route.query.welcome === '1')

const loading = ref(true)
const loadError = ref('')
const repo = ref<ContentRepository | null>(null)
const runs = ref<SyncRun[]>([])

async function load() {
  loading.value = true
  loadError.value = ''
  try {
    repo.value = await fetchContentRepository()
    runs.value = repo.value ? await fetchSyncRuns(20) : []
  } catch (e) {
    loadError.value = formatApiError(e, '加载失败')
  } finally {
    loading.value = false
  }
}
onMounted(load)

/* ============ 向导 ============ */

const DEFAULT_GITEA = (import.meta.env.VITE_GITEA_URL as string | undefined) || ''
const DEFAULT_WEBHOOK = (import.meta.env.VITE_WEBHOOK_BASE_URL as string | undefined) || 'https://v1.pvpgood.com'

const step = ref<1 | 2 | 3>(1)
const provider = ref<'gitea' | 'github'>('gitea')
const useGitHub = computed(() => provider.value === 'github')
const repoIsGitHub = computed(() => repo.value?.giteaUrl === GITHUB_REPOSITORY_URL)
const githubRepositoryUrl = ref('')
const githubRepository = computed(() => {
  const match = /^https:\/\/github\.com\/([a-z0-9][a-z0-9-]{0,38})\/([a-z0-9_.-]{1,104})\/?$/i.exec(githubRepositoryUrl.value.trim())
  if (!match) return null
  const name = match[2].replace(/\.git$/i, '')
  return name.length && name.length <= 100 && name !== '.' && name !== '..' ? { owner: match[1], name } : null
})
const form = reactive({
  giteaUrl: DEFAULT_GITEA,
  token: '',
  owner: '',
  name: 'blog-content',
  private: true,
  branch: '',
  webhookBaseUrl: DEFAULT_WEBHOOK,
})
const stepError = ref('')
const fieldErrors = ref<Record<string, string[]>>({})
const connecting = ref(false)
const connected = ref<ConnectRepositoryResult | null>(null)

const isHttpUrl = (value: string) => /^https?:\/\/[^\s/]+/i.test(value.trim())
const giteaBase = computed(() => form.giteaUrl.trim().replace(/\/+$/, ''))
const tokenPage = computed(() => (isHttpUrl(form.giteaUrl) ? `${giteaBase.value}/user/settings/applications` : ''))
const repoPreview = computed(() => useGitHub.value
  ? githubRepository.value ? `${githubRepository.value.owner}/${githubRepository.value.name}` : '—'
  : `${form.owner.trim() || '令牌所属用户'}/${form.name.trim() || '…'}`)
const webhookPreview = computed(() => `${form.webhookBaseUrl.trim().replace(/\/+$/, '')}/api/hooks/content`)

function changeProvider() {
  form.token = ''
  stepError.value = ''
  fieldErrors.value = {}
}

function next() {
  stepError.value = ''
  if (step.value === 1) {
    if (!useGitHub.value && !isHttpUrl(form.giteaUrl)) return (stepError.value = '请填写 Gitea 地址，例如 https://git.example.com')
    if (!form.token.trim()) return (stepError.value = '请填写仓库访问令牌')
    step.value = 2
  } else if (step.value === 2) {
    if (useGitHub.value) {
      if (!githubRepository.value) return (stepError.value = '请填写 GitHub 仓库地址，例如 https://github.com/owner/blog-content')
    } else {
      if (!/^[A-Za-z0-9_.-]{1,100}$/.test(form.name.trim())) return (stepError.value = '仓库名只能包含字母、数字、-、_、.')
      if (form.owner.trim() && !/^[A-Za-z0-9_.-]{1,100}$/.test(form.owner.trim())) return (stepError.value = '所有者名称不合法')
    }
    if (form.branch.trim() && !/^[A-Za-z0-9_./-]{1,100}$/.test(form.branch.trim())) return (stepError.value = '分支名不合法')
    step.value = 3
  }
}

function back() {
  stepError.value = ''
  if (step.value > 1) step.value = (step.value - 1) as 1 | 2
}

async function connect() {
  if (connecting.value) return
  stepError.value = ''
  fieldErrors.value = {}
  if (useGitHub.value && !githubRepository.value) return (stepError.value = '请返回上一步检查 GitHub 仓库地址')
  if (!useGitHub.value && !isHttpUrl(form.webhookBaseUrl)) return (stepError.value = '请填写 Webhook 回调地址，例如 https://api.example.com')

  connecting.value = true
  try {
    connected.value = await connectContentRepository({
      ...form,
      ...(useGitHub.value ? githubRepository.value : null),
      giteaUrl: useGitHub.value ? GITHUB_REPOSITORY_URL : giteaBase.value,
      webhookBaseUrl: useGitHub.value ? undefined : form.webhookBaseUrl,
    })
    form.token = ''
    repo.value = connected.value.repository
    runs.value = await fetchSyncRuns(20)
  } catch (e) {
    if (e instanceof ApiError && e.fieldErrors) fieldErrors.value = e.fieldErrors
    stepError.value = connectErrorText(e)
  } finally {
    connecting.value = false
  }
}

function connectErrorText(e: unknown): string {
  if (e instanceof ApiError) {
    if (e.code === 'content.invalid-token') return '仓库访问令牌无效或已过期，请回到第 1 步检查'
    if (e.code?.startsWith('content.github-')) return e.message
    if (e.code === 'content.repository-create-forbidden' || e.code === 'content.repository-not-admin' || e.code === 'content.gitea-forbidden')
      return `${e.message}（回到第 1 步换一个权限足够的令牌）`
  }
  return formatApiError(e, '连接失败')
}

function finishWizard() {
  connected.value = null
  if (welcome.value) router.replace('/admin')
}

/* ============ 已连接：操作 ============ */

const busy = ref<'' | 'sync' | 'webhook' | 'template' | 'token' | 'disconnect'>('')
const notice = ref<{ kind: 'ok' | 'err'; text: string } | null>(null)
const showWebhookForm = ref(false)
const webhookBase = ref('')
const showTokenForm = ref(false)
const newToken = ref('')
const expanded = ref<Record<string, boolean>>({})

function say(kind: 'ok' | 'err', text: string) {
  notice.value = { kind, text }
}

async function run<T>(kind: typeof busy.value, action: () => Promise<T>, done: (value: T) => string) {
  if (busy.value) return
  busy.value = kind
  notice.value = null
  try {
    say('ok', done(await action()))
  } catch (e) {
    say('err', formatApiError(e, '操作失败'))
  } finally {
    busy.value = ''
  }
}

const syncNow = () => run('sync', syncContentNow, (r) => {
  runs.value = [r, ...runs.value.filter((x) => x.id !== r.id)]
  if (repo.value) repo.value = { ...repo.value, lastSync: r }
  expanded.value[r.id] = r.errors.length > 0
  return r.outcome === 'succeeded'
    ? `同步完成：新增 ${r.added} · 更新 ${r.updated} · 下线 ${r.removed} · 未变化 ${r.unchanged}`
    : `同步失败，共 ${r.errors.length} 个错误，详见下方同步记录`
})

const repairWebhook = () => run('webhook', () => repairRepositoryWebhook(webhookBase.value), (r) => {
  repo.value = r
  showWebhookForm.value = false
  return `Webhook 已重建：${r.webhook?.url ?? ''}`
})

const addTemplate = () => run('template', applyRepositoryTemplate, (r) => {
  const parts: string[] = []
  if (r.filesAdded.length) parts.push(`补充 ${r.filesAdded.length} 个模板文件：${r.filesAdded.join('、')}`)
  if (r.filesUpdated.length) parts.push(`Blog 插件已更新（${r.filesUpdated.join('、')}），拉取后在 Obsidian 里重新加载插件即可`)
  return parts.length ? `已${parts.join('；')}` : '模板文件都已存在，Blog 插件也是最新版本'
})

const saveToken = () => {
  if (!newToken.value.trim()) return say('err', '请填写新的令牌')
  return run('token', () => replaceRepositoryToken(newToken.value.trim()), (r) => {
    repo.value = { ...r, lastSync: repo.value?.lastSync ?? r.lastSync }
    newToken.value = ''
    showTokenForm.value = false
    return `令牌已更换（${r.tokenUser}）`
  })
}

async function disconnect() {
  if (!repo.value) return
  const removed = repoIsGitHub.value ? '后端保存的令牌' : '仓库上的 Webhook 和后端保存的令牌'
  if (!confirm(`断开与 ${repo.value.owner}/${repo.value.name} 的连接？\n\n会删除${removed}；已同步的文章与远端仓库会保留。`)) return
  await run('disconnect', disconnectContentRepository, () => {
    repo.value = null
    runs.value = []
    step.value = 1
    return '已断开连接'
  })
}

async function copy(text: string) {
  try {
    await navigator.clipboard.writeText(text)
    say('ok', '已复制')
  } catch {
    say('err', '复制失败，请手动选择复制')
  }
}

/* ============ 展示 ============ */

const TRIGGER_LABEL: Record<SyncTrigger, string> = {
  webhook: '推送',
  poll: '轮询',
  manual: '手动',
  unlock: '解锁',
  connect: '连接',
  lock: '紧急下线',
  schedule: '定时发布',
}

const fmtTime = (iso: string | null | undefined) =>
  iso ? new Date(iso).toLocaleString('zh-CN', { hour12: false }) : '—'

function duration(r: SyncRun) {
  const ms = new Date(r.finishedAt).getTime() - new Date(r.startedAt).getTime()
  return ms < 1000 ? `${ms} ms` : `${(ms / 1000).toFixed(1)} s`
}

const commitUrl = (sha: string | null) => (repo.value && sha ? `${repo.value.webUrl}/commit/${sha}` : '')

function issueWhere(i: { path: string | null; field: string | null }) {
  if (!i.path) return '仓库'
  return i.field ? `${i.path} · ${i.field}` : i.path
}
</script>

<template>
  <header class="head">
    <h1 class="title">内容仓库</h1>
    <p class="muted">
      推送到 Gitea 或 GitHub 内容仓库后，博客同步指定分支的文章。
      这里管理仓库和同步记录。GitHub 文章可在「文章」中编辑。
    </p>
  </header>

  <p v-if="loading" class="muted">加载中…</p>
  <p v-else-if="loadError" class="err"><Icon name="info" :size="13" /> {{ loadError }}</p>

  <!-- ==================== 连接成功 ==================== -->
  <section v-else-if="connected" class="card done">
    <h2 class="h-section ok"><Icon name="check" :size="16" /> {{ connected.created ? '仓库已创建并连接' : '仓库已连接' }}</h2>

    <dl class="kv">
      <dt>仓库</dt>
      <dd><a :href="connected.repository.webUrl" target="_blank" rel="noopener">{{ connected.repository.owner }}/{{ connected.repository.name }}</a> · {{ connected.repository.branch }}</dd>
      <dt v-if="!repoIsGitHub">模板文件</dt>
      <dd v-if="!repoIsGitHub">
        <template v-if="connected.templateFilesAdded.length">
          写入 {{ connected.templateFilesAdded.length }} 个
          <details class="files">
            <summary>查看</summary>
            <ul><li v-for="f in connected.templateFilesAdded" :key="f"><code>{{ f }}</code></li></ul>
          </details>
        </template>
        <span v-else class="dim">都已存在，未改动</span>
      </dd>
      <dt>同步方式</dt>
      <dd v-if="repoIsGitHub">每 5 分钟检查一次，也可以立即同步</dd>
      <dd v-else>Webhook · <code>{{ connected.repository.webhook?.url }}</code></dd>
      <dt>首次同步</dt>
      <dd v-if="connected.repository.lastSync">
        <span class="badge" :data-outcome="connected.repository.lastSync.outcome">{{ connected.repository.lastSync.outcome === 'succeeded' ? '成功' : '失败' }}</span>
        <template v-if="connected.repository.lastSync.outcome === 'succeeded'">
          新增 {{ connected.repository.lastSync.added }} · 更新 {{ connected.repository.lastSync.updated }} · 下线 {{ connected.repository.lastSync.removed }}
        </template>
        <template v-else>{{ connected.repository.lastSync.errors.length }} 个错误，完成后可在同步记录里查看</template>
      </dd>
      <dd v-else class="dim">未执行</dd>
    </dl>

    <div class="next">
      <h3>接下来：在电脑上用 Obsidian 写作</h3>
      <ol>
        <li>
          克隆仓库（私有仓库需要配置 Git 凭据）：
          <div class="copy-box">
            <code>git clone {{ connected.repository.cloneUrl }}</code>
            <button class="op" type="button" @click="copy(`git clone ${connected.repository.cloneUrl}`)"><Icon name="copy" :size="12" /> 复制</button>
          </div>
        </li>
        <li>Obsidian →「打开本地仓库」→ 选择克隆下来的文件夹，提示信任插件时选择信任。</li>
        <li v-if="repoIsGitHub">将带有 front matter 的 Markdown 放到 <code>posts/</code> 下，提交并推送到已连接分支。</li>
        <li v-else>命令面板 →「Blog: 新建文章」开始写；写完取消勾选 <code>draft</code>，用 Git 插件「Commit-and-sync」推送即可发布。</li>
      </ol>
    </div>

    <div class="actions">
      <button class="btn-primary" type="button" @click="finishWizard">{{ welcome ? '完成，进入后台' : '完成' }}</button>
    </div>
  </section>

  <!-- ==================== 未连接：向导 ==================== -->
  <template v-else-if="!repo">
    <p v-if="welcome" class="welcome">
      <Icon name="check" :size="14" />
      <span>管理员已创建。<strong>第 2 步：连接内容仓库</strong>，也可以稍后在这里完成。</span>
      <RouterLink class="skip" to="/admin">跳过</RouterLink>
    </p>

    <ol class="steps" aria-label="步骤">
      <li :class="{ active: step === 1, done: step > 1 }"><span>1</span> 平台与令牌</li>
      <li :class="{ active: step === 2, done: step > 2 }"><span>2</span> 仓库</li>
      <li :class="{ active: step === 3 }"><span>3</span> {{ useGitHub ? '确认连接' : 'Webhook 与确认' }}</li>
    </ol>

    <form class="card wizard" @submit.prevent="step === 3 ? connect() : next()">
      <!-- 第 1 步 -->
      <template v-if="step === 1">
        <div class="field">
          <label for="repo-provider">仓库平台</label>
          <select id="repo-provider" v-model="provider" @change="changeProvider">
            <option value="gitea">Gitea</option>
            <option value="github">GitHub.com</option>
          </select>
        </div>
        <div v-if="!useGitHub" class="field">
          <label for="gitea-url">Gitea 地址</label>
          <input id="gitea-url" v-model="form.giteaUrl" type="url" placeholder="https://git.example.com" autocomplete="off" />
          <small class="hint">后端要能访问这个地址（它会从这里读取文章）。</small>
          <small v-if="fieldErrors.giteaUrl" class="field-err">{{ fieldErrors.giteaUrl[0] }}</small>
        </div>
        <div class="field">
          <label for="gitea-token">访问令牌</label>
          <input id="gitea-token" v-model="form.token" type="password" autocomplete="off" spellcheck="false" placeholder="粘贴仓库访问令牌" />
          <small v-if="fieldErrors.token" class="field-err">{{ fieldErrors.token[0] }}</small>
        </div>
        <div v-if="useGitHub" class="tip">
          <p>在 <a href="https://github.com/settings/personal-access-tokens/new" target="_blank" rel="noopener">GitHub 创建细粒度访问令牌</a>，选择已有仓库并授予 <code>Contents: Read-only</code>。</p>
          <p class="dim">支持私有仓库。令牌加密保存在后端。</p>
        </div>
        <div v-else class="tip">
          <p>
            在 Gitea
            <a v-if="tokenPage" :href="tokenPage" target="_blank" rel="noopener">设置 → 应用 → 生成令牌 <Icon name="external" :size="11" /></a>
            <span v-else>设置 → 应用 → 生成令牌</span>，勾选以下权限：
          </p>
          <ul>
            <li><code>repository</code>：读写（写入模板、配置 Webhook、回报同步状态）</li>
            <li><code>user</code>：读写（新建个人仓库需要；只连接已有仓库时「读」即可）</li>
          </ul>
          <p class="dim">令牌加密保存在后端，页面上不会再显示。</p>
        </div>
      </template>

      <!-- 第 2 步 -->
      <template v-else-if="step === 2">
        <div v-if="useGitHub" class="field">
          <label for="github-repo-url">GitHub 仓库地址</label>
          <input id="github-repo-url" v-model="githubRepositoryUrl" type="url" placeholder="https://github.com/owner/blog-content" autocomplete="off" spellcheck="false" />
          <small class="hint">粘贴仓库首页或 HTTPS 克隆地址。连接后会立即拉取文章。</small>
        </div>
        <div v-else class="grid2">
          <div class="field">
            <label for="repo-owner">所有者（可选）</label>
            <input id="repo-owner" v-model="form.owner" maxlength="100" placeholder="留空 = 令牌所属用户" autocomplete="off" />
          </div>
          <div class="field">
            <label for="repo-name">仓库名</label>
            <input id="repo-name" v-model="form.name" maxlength="100" autocomplete="off" />
            <small v-if="fieldErrors.name" class="field-err">{{ fieldErrors.name[0] }}</small>
          </div>
        </div>
        <div class="grid2">
          <div class="field">
            <label for="repo-branch">分支（可选）</label>
            <input id="repo-branch" v-model="form.branch" maxlength="100" :placeholder="useGitHub ? '留空 = 使用仓库默认分支' : '留空 = 默认分支（新仓库为 main）'" autocomplete="off" />
          </div>
          <label v-if="!useGitHub" class="check">
            <input v-model="form.private" type="checkbox" />
            <span>设为私有仓库（仅新建时生效）</span>
          </label>
        </div>
        <div v-if="useGitHub" class="tip">
          <p>请选择已初始化的仓库。博客只读取指定分支；用有写入权限的 Git 凭据提交文章。</p>
        </div>
        <div v-else class="tip">
          <p><strong>仓库不存在</strong>：自动创建，并写入 README、文章模板、示例草稿和预置的 Obsidian 配置（含 Git、Blog 插件）。</p>
          <p><strong>仓库已存在</strong>：只补充缺失的模板文件，不会覆盖已有内容；仓库里已有文章时不写示例文章。</p>
        </div>
      </template>

      <!-- 第 3 步 -->
      <template v-else>
        <div v-if="!useGitHub" class="field">
          <label for="webhook-base">Webhook 回调地址（后端的公网地址）</label>
          <input id="webhook-base" v-model="form.webhookBaseUrl" type="url" placeholder="https://v1.example.com" autocomplete="off" />
          <small class="hint">Gitea 推送后会通知 <code>{{ webhookPreview }}</code>，所以这个地址需要 Gitea 能访问到。没配通也没关系，后端每 5 分钟会自动检查一次。</small>
          <small v-if="fieldErrors.webhookBaseUrl" class="field-err">{{ fieldErrors.webhookBaseUrl[0] }}</small>
        </div>

        <dl class="kv summary">
          <dt>平台</dt><dd>{{ useGitHub ? 'GitHub.com' : giteaBase }}</dd>
          <dt>仓库</dt><dd>{{ repoPreview }}{{ form.branch.trim() ? ` · ${form.branch.trim()}` : '' }}{{ useGitHub ? '' : form.private ? ' · 私有' : ' · 公开' }}</dd>
          <dt>同步方式</dt>
          <dd v-if="useGitHub">每 5 分钟轮询，可手动同步</dd>
          <dd v-else><code>{{ webhookPreview }}</code></dd>
        </dl>

        <ul v-if="connecting" class="progress">
          <li>{{ useGitHub ? '校验令牌 → 读取仓库 → 首次同步…' : '校验令牌 → 创建或读取仓库 → 写入模板 → 配置 Webhook → 首次同步…' }}</li>
        </ul>
      </template>

      <p v-if="stepError" class="err"><Icon name="info" :size="13" /> {{ stepError }}</p>

      <div class="actions">
        <button v-if="step > 1" class="btn-ghost" type="button" :disabled="connecting" @click="back">上一步</button>
        <button class="btn-primary" type="submit" :disabled="connecting">
          {{ step < 3 ? '下一步' : connecting ? '正在连接…' : '连接并初始化' }}
        </button>
      </div>
    </form>
  </template>

  <!-- ==================== 已连接 ==================== -->
  <template v-else>
    <section class="card">
      <div class="repo-head">
        <div>
          <h2 class="repo-name">
            <Icon name="git" :size="16" />
            <a :href="repo.webUrl" target="_blank" rel="noopener">{{ repo.owner }}/{{ repo.name }}</a>
            <span class="chip">{{ repo.branch }}</span>
          </h2>
          <p class="dim">令牌用户 {{ repo.tokenUser }} · 连接于 {{ fmtTime(repo.connectedAt) }}</p>
        </div>
        <button class="btn-primary" type="button" :disabled="!!busy" @click="syncNow">
          {{ busy === 'sync' ? '同步中…' : '立即同步' }}
        </button>
      </div>

      <div class="copy-box">
        <code>git clone {{ repo.cloneUrl }}</code>
        <button class="op" type="button" @click="copy(`git clone ${repo.cloneUrl}`)"><Icon name="copy" :size="12" /> 复制</button>
      </div>

      <dl class="kv">
        <dt>同步方式</dt>
        <dd v-if="repoIsGitHub">GitHub · 每 5 分钟轮询，可手动同步</dd>
        <dd v-else-if="repo.webhook">
          <code>{{ repo.webhook.url }}</code>
          <span class="dim">· {{ repo.webhook.lastReceivedAt ? `最近收到推送 ${fmtTime(repo.webhook.lastReceivedAt)}` : '尚未收到推送' }}</span>
        </dd>
        <dd v-else class="warn-text">未配置，推送后不会立即同步（后端仍会每 5 分钟检查一次）</dd>
        <dt>最近同步</dt>
        <dd v-if="repo.lastSync">
          <span class="badge" :data-outcome="repo.lastSync.outcome">{{ repo.lastSync.outcome === 'succeeded' ? '成功' : repo.lastSync.outcome === 'failed' ? '失败' : '跳过' }}</span>
          {{ fmtTime(repo.lastSync.finishedAt) }}
        </dd>
        <dd v-else class="dim">还没有同步过</dd>
      </dl>

      <p v-if="notice" class="notice" :data-kind="notice.kind">
        <Icon :name="notice.kind === 'ok' ? 'check' : 'info'" :size="13" /> {{ notice.text }}
      </p>

      <details class="maint">
        <summary>维护</summary>
        <div class="maint-body">
          <div v-if="!repoIsGitHub" class="maint-row">
            <div>
              <strong>修复 Webhook</strong>
              <p class="dim">推送后没有自动同步、Webhook 被删除，或后端地址变了时使用；会生成新的签名密钥。</p>
            </div>
            <button class="op" type="button" :disabled="!!busy" @click="showWebhookForm = !showWebhookForm">修复</button>
          </div>
          <form v-if="!repoIsGitHub && showWebhookForm" class="inline-form" @submit.prevent="repairWebhook">
            <input v-model="webhookBase" type="url" placeholder="新的回调地址（留空 = 沿用当前地址）" />
            <button class="btn-primary sm" type="submit" :disabled="!!busy">{{ busy === 'webhook' ? '处理中…' : '重建 Webhook' }}</button>
          </form>

          <div v-if="!repoIsGitHub" class="maint-row">
            <div>
              <strong>补充模板文件</strong>
              <p class="dim">把后端新版本带来的模板文件（如插件更新）补进仓库；已存在的文件不会被覆盖。</p>
            </div>
            <button class="op" type="button" :disabled="!!busy" @click="addTemplate">{{ busy === 'template' ? '处理中…' : '补充' }}</button>
          </div>

          <div class="maint-row">
            <div>
              <strong>更换令牌</strong>
              <p class="dim">令牌过期或被撤销、同步报「令牌无效」时使用。</p>
            </div>
            <button class="op" type="button" :disabled="!!busy" @click="showTokenForm = !showTokenForm">更换</button>
          </div>
          <form v-if="showTokenForm" class="inline-form" @submit.prevent="saveToken">
            <input v-model="newToken" type="password" autocomplete="off" spellcheck="false" placeholder="新的仓库访问令牌" />
            <button class="btn-primary sm" type="submit" :disabled="!!busy">{{ busy === 'token' ? '验证中…' : '保存' }}</button>
          </form>

          <div class="maint-row">
            <div>
              <strong>断开连接</strong>
              <p class="dim">{{ repoIsGitHub ? '删除保存的令牌；已同步的文章和远端仓库保留。' : '删除 Webhook 与保存的令牌；已同步的文章和远端仓库保留。' }}</p>
            </div>
            <button class="op danger" type="button" :disabled="!!busy" @click="disconnect">断开</button>
          </div>
        </div>
      </details>
    </section>

    <section class="runs">
      <h2 class="h-section">同步记录</h2>
      <p v-if="!runs.length" class="empty">还没有同步记录。</p>
      <ul v-else class="run-list">
        <li v-for="r in runs" :key="r.id" class="run" :data-outcome="r.outcome">
          <div class="run-main">
            <span class="badge" :data-outcome="r.outcome">{{ r.outcome === 'succeeded' ? '成功' : r.outcome === 'failed' ? '失败' : '跳过' }}</span>
            <span class="trigger">{{ TRIGGER_LABEL[r.trigger] ?? r.trigger }}</span>
            <a v-if="r.commit" class="commit" :href="commitUrl(r.commit)" target="_blank" rel="noopener">{{ r.commit.slice(0, 8) }}</a>
            <span v-if="r.outcome === 'succeeded'" class="counts">
              <span v-if="r.added" title="新增">+{{ r.added }}</span>
              <span v-if="r.updated" title="更新">~{{ r.updated }}</span>
              <span v-if="r.removed" title="下线（文件已删除）">−{{ r.removed }}</span>
              <span class="dim">{{ r.unchanged }} 未变</span>
            </span>
            <span v-else-if="r.errors.length" class="counts err-count">{{ r.errors.length }} 个错误</span>
            <span class="time dim">{{ fmtTime(r.startedAt) }} · {{ duration(r) }}</span>
            <button
              v-if="r.errors.length || r.warnings.length"
              class="op"
              type="button"
              @click="expanded[r.id] = !expanded[r.id]"
            >{{ expanded[r.id] ? '收起' : `详情${r.warnings.length ? `（${r.warnings.length} 个提示）` : ''}` }}</button>
          </div>
          <ul v-if="expanded[r.id]" class="issues">
            <li v-for="(i, idx) in r.errors" :key="`e${idx}`" class="issue error">
              <span class="where">{{ issueWhere(i) }}</span><span>{{ i.message }}</span>
            </li>
            <li v-for="(i, idx) in r.warnings" :key="`w${idx}`" class="issue warning">
              <span class="where">{{ issueWhere(i) }}</span><span>{{ i.message }}</span>
            </li>
          </ul>
        </li>
      </ul>
    </section>
  </template>
</template>

<style scoped>
.head .muted { margin: 0; max-width: 720px; line-height: 1.7; }

.card {
  padding: 1.1rem 1.3rem;
  background: var(--bg-elev);
  border: 1px solid var(--border);
  border-radius: var(--radius);
  display: flex;
  flex-direction: column;
  gap: 0.9rem;
  max-width: 820px;
  margin-bottom: 1.2rem;
}
.h-section { margin: 0; display: flex; align-items: center; gap: 0.4rem; font-size: 0.98rem; font-weight: 700; }
.h-section.ok { color: var(--accent); }
.dim { color: var(--text-soft); font-size: 0.8rem; }
.err { margin: 0; display: inline-flex; align-items: center; gap: 0.35rem; font-size: 0.84rem; }
.warn-text { color: var(--warn); }
code {
  font-family: var(--font-code);
  font-size: 0.8em;
  background: var(--code-bg);
  border: 1px solid var(--border);
  padding: 0.05em 0.4em;
  border-radius: 4px;
  word-break: break-all;
}

/* 欢迎条 */
.welcome {
  display: flex; align-items: center; gap: 0.5rem; flex-wrap: wrap;
  max-width: 820px; margin: 0 0 1rem; padding: 0.7rem 1rem;
  background: var(--accent-soft); border: 1px solid var(--accent); border-radius: var(--radius);
  color: var(--text); font-size: 0.86rem;
}
.welcome :deep(svg) { color: var(--accent); }
.skip { margin-left: auto; color: var(--text-muted); font-size: 0.8rem; }
.skip:hover { color: var(--accent); }

/* 步骤条 */
.steps {
  list-style: none; margin: 0 0 0.8rem; padding: 0;
  display: flex; gap: 0.5rem; flex-wrap: wrap; max-width: 820px;
}
.steps li {
  display: inline-flex; align-items: center; gap: 0.45rem;
  padding: 0.35rem 0.8rem 0.35rem 0.4rem;
  border: 1px solid var(--border); border-radius: 999px;
  color: var(--text-soft); font-size: 0.82rem;
}
.steps li span {
  display: inline-flex; align-items: center; justify-content: center;
  width: 1.4rem; height: 1.4rem; border-radius: 50%;
  background: var(--bg-soft); font-size: 0.74rem; font-weight: 700;
}
.steps li.active { border-color: var(--accent); color: var(--accent); font-weight: 600; }
.steps li.active span { background: var(--accent); color: var(--on-accent); }
.steps li.done { color: var(--text-muted); }
.steps li.done span { background: var(--accent-soft); color: var(--accent); }

/* 表单 */
.field { display: flex; flex-direction: column; gap: 0.3rem; }
.field label { font-size: 0.78rem; color: var(--text-soft); }
.inline-form input {
  padding: 0.5rem 0.75rem;
  background: var(--bg-elev-strong);
  border: 1px solid var(--border);
  border-radius: 8px;
  color: var(--text);
  font-family: var(--font-display);
  font-size: 0.9rem;
  min-width: 0;
}
.field input { min-width: 0; }
.inline-form input:focus { outline: none; border-color: var(--accent); }
.hint { color: var(--text-soft); font-size: 0.76rem; line-height: 1.6; }
.field-err { color: var(--danger); font-size: 0.76rem; }
.grid2 { display: grid; grid-template-columns: 1fr 1fr; gap: 0.8rem; align-items: end; }
@media (max-width: 640px) { .grid2 { grid-template-columns: 1fr; } }
.check { display: inline-flex; align-items: center; gap: 0.45rem; font-size: 0.86rem; padding-bottom: 0.55rem; }

.tip {
  padding: 0.7rem 0.9rem;
  background: var(--bg-soft);
  border-radius: 8px;
  font-size: 0.82rem;
  line-height: 1.7;
  color: var(--text-muted);
}
.tip p { margin: 0 0 0.3rem; }
.tip p:last-child { margin-bottom: 0; }
.tip ul, .next ol { margin: 0.2rem 0 0.4rem; padding-left: 1.2rem; }
.tip a { color: var(--accent); display: inline-flex; align-items: center; gap: 0.2rem; }

.kv { display: grid; grid-template-columns: max-content 1fr; gap: 0.45rem 1rem; margin: 0; font-size: 0.86rem; }
.kv dt { color: var(--text-soft); }
.kv dd { margin: 0; min-width: 0; }
.kv a { color: var(--accent); }
.summary { padding: 0.7rem 0.9rem; border: 1px dashed var(--border-strong); border-radius: 8px; }
.progress { margin: 0; padding-left: 1.1rem; color: var(--text-muted); font-size: 0.82rem; }

.actions { display: flex; gap: 0.5rem; justify-content: flex-end; }
.btn-primary { white-space: nowrap; }
.btn-ghost { white-space: nowrap; }
.op { white-space: nowrap; }

/* 连接成功 */
.files { display: inline-block; margin-left: 0.4rem; }
.files summary { cursor: pointer; color: var(--accent); font-size: 0.8rem; }
.files ul { margin: 0.4rem 0 0; padding-left: 1.1rem; font-size: 0.8rem; }
.next { padding: 0.8rem 1rem; background: var(--bg-soft); border-radius: 8px; font-size: 0.86rem; line-height: 1.7; }
.next h3 { margin: 0 0 0.3rem; font-size: 0.9rem; }
.next li { margin-bottom: 0.3rem; }

.copy-box {
  display: flex; align-items: center; gap: 0.5rem;
  padding: 0.5rem 0.7rem;
  background: var(--bg-elev-strong);
  border: 1px solid var(--border);
  border-radius: 8px;
  margin-top: 0.3rem;
}
.copy-box code { flex: 1; background: none; border: 0; padding: 0; font-size: 0.8rem; }

/* 已连接 */
.repo-head { display: flex; justify-content: space-between; align-items: flex-start; gap: 1rem; flex-wrap: wrap; }
.repo-name { margin: 0 0 0.2rem; display: flex; align-items: center; gap: 0.45rem; font-size: 1.05rem; }
.repo-name a { color: var(--text); }
.repo-name a:hover { color: var(--accent); }
.repo-head .dim { margin: 0; }
.chip { font-size: 0.72rem; font-weight: 500; padding: 0.05rem 0.5rem; border-radius: 999px; background: var(--bg-soft); color: var(--text-muted); }

.badge {
  display: inline-block;
  padding: 0.02rem 0.5rem;
  border-radius: 999px;
  border: 1px solid;
  font-size: 0.72rem;
  font-weight: 600;
  margin-right: 0.3rem;
}
.badge[data-outcome='succeeded'] { color: var(--accent); border-color: var(--accent); background: var(--accent-soft); }
.badge[data-outcome='failed'] { color: var(--danger); border-color: var(--danger); background: var(--danger-soft); }
.badge[data-outcome='skipped'] { color: var(--text-soft); border-color: var(--border-strong); }

.notice { margin: 0; display: flex; align-items: center; gap: 0.4rem; font-size: 0.84rem; }
.notice[data-kind='ok'] { color: var(--accent); }
.notice[data-kind='err'] { color: var(--danger); }

.maint { border-top: 1px dashed var(--border); padding-top: 0.6rem; }
.maint summary { cursor: pointer; font-size: 0.84rem; color: var(--text-muted); }
.maint summary:hover { color: var(--accent); }
.maint-body { display: flex; flex-direction: column; gap: 0.7rem; margin-top: 0.7rem; }
.maint-row { display: flex; justify-content: space-between; align-items: center; gap: 1rem; }
.maint-row strong { font-size: 0.86rem; }
.maint-row p { margin: 0.1rem 0 0; }
.inline-form { display: flex; gap: 0.5rem; }
.inline-form input { flex: 1; }

/* 同步记录 */
.runs { max-width: 820px; display: flex; flex-direction: column; gap: 0.6rem; }
.run-list { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; }
.run { border-bottom: 1px solid var(--border); padding: 0.55rem 0.2rem; }
.run-main { display: flex; align-items: center; gap: 0.6rem; flex-wrap: wrap; font-size: 0.84rem; }
.run-main .badge { margin-right: 0; }
.trigger { color: var(--text-muted); min-width: 2.5em; }
.commit { font-family: var(--font-code); font-size: 0.78rem; color: var(--text-muted); }
.commit:hover { color: var(--accent); }
.counts { display: inline-flex; gap: 0.45rem; font-variant-numeric: tabular-nums; }
.err-count { color: var(--danger); }
.time { margin-left: auto; }
.issues { list-style: none; margin: 0.5rem 0 0.2rem; padding: 0; display: flex; flex-direction: column; gap: 0.3rem; }
.issue { display: flex; gap: 0.6rem; font-size: 0.8rem; line-height: 1.55; padding: 0.35rem 0.6rem; border-radius: 6px; }
.issue.error { background: var(--danger-soft); }
.issue.warning { background: var(--warn-soft); }
.where { font-family: var(--font-code); font-size: 0.76rem; color: var(--text-muted); flex-shrink: 0; max-width: 45%; word-break: break-all; }
.empty { padding: 1.5rem; border: 1px dashed var(--border); border-radius: var(--radius); text-align: center; color: var(--text-soft); }
</style>
