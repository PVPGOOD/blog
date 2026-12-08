<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { createTokenApi, deleteToken, fetchPermissions, fetchTokens, revokeToken, type AdminTokenItem, type CreatedToken, type PermissionDefinition } from '@/api/auth'
import { formatApiError } from '@/api/http'
import { Icon } from '@blog/common/components'

const items = ref<AdminTokenItem[]>([])
const loading = ref(true)
const error = ref('')

const formName = ref('automation')
const formExpires = ref<number | ''>('')
const creating = ref(false)
const justCreated = ref<CreatedToken | null>(null)
const permissions = ref<PermissionDefinition[]>([])
/** 默认只给只读权限：Token 泄露时影响最小 */
const formScopes = ref<string[]>(['posts.read-drafts'])

async function load() {
  loading.value = true
  error.value = ''
  try {
    const [tokens, perms] = await Promise.all([fetchTokens(), permissions.value.length ? Promise.resolve(permissions.value) : fetchPermissions()])
    items.value = tokens
    permissions.value = perms
  } catch (e) {
    error.value = (e as Error).message
  } finally {
    loading.value = false
  }
}
onMounted(load)

async function create() {
  if (!formName.value.trim() || creating.value) return
  creating.value = true
  error.value = ''
  try {
    const token = await createTokenApi(
      formName.value.trim(),
      formScopes.value,
      formExpires.value === '' ? undefined : Number(formExpires.value)
    )
    justCreated.value = token
    await load()
    formName.value = 'automation'
    formExpires.value = ''
  } catch (e) {
    error.value = formatApiError(e, '生成失败')
  } finally {
    creating.value = false
  }
}

async function copyToken() {
  if (!justCreated.value) return
  try {
    await navigator.clipboard.writeText(justCreated.value.token)
  } catch {
    /* ignore */
  }
}

async function revoke(t: AdminTokenItem) {
  if (!confirm('撤销后该 token 立即失效，可继续保留记录或删除。继续吗？')) return
  try {
    await revokeToken(t.id)
    await load()
  } catch (e) {
    error.value = (e as Error).message
  }
}

async function remove(t: AdminTokenItem) {
  if (!confirm('删除后无法恢复，确认？')) return
  try {
    await deleteToken(t.id)
    items.value = items.value.filter((x) => x.id !== t.id)
  } catch (e) {
    error.value = (e as Error).message
  }
}
</script>

<template>
  <header class="head">
    <h1 class="title">API Token</h1>
    <p class="muted">
      给脚本、自动化使用的长效访问凭证（文章通过内容仓库发布，不需要 Token）。
      在请求头加 <code>Authorization: Bearer &lt;token&gt;</code> 调用；Token 只能使用勾选的作用域（且不超过你自己的权限）。
    </p>
  </header>

  <section class="form-block">
    <h2 class="h-section">新建 Token</h2>
    <div class="form">
      <div class="field">
        <label>名字</label>
        <input v-model="formName" type="text" placeholder="obsidian-laptop" maxlength="80" />
      </div>
      <div class="field small">
        <label>有效期（天，可空）</label>
        <input v-model.number="formExpires" type="number" min="1" max="3650" placeholder="留空 = 长期" />
      </div>
      <button class="btn-primary" type="button" :disabled="creating" @click="create">
        生成
      </button>
    </div>
    <fieldset class="scopes">
      <legend>作用域</legend>
      <label v-for="p in permissions" :key="p.name" class="scope">
        <input v-model="formScopes" type="checkbox" :value="p.name" />
        <code>{{ p.name }}</code>
        <span class="dim">{{ p.description }}</span>
      </label>
    </fieldset>
    <p v-if="error" class="err">{{ error }}</p>
  </section>

  <section v-if="justCreated" class="just-created">
    <header>
      <Icon name="check" :size="14" />
      <span>已生成。<strong>下方明文 token 仅展示一次，请立即保存。</strong></span>
    </header>
    <div class="token-box">
      <code>{{ justCreated.token }}</code>
      <button class="btn-ghost" type="button" @click="copyToken">复制</button>
    </div>
    <button class="btn-text" type="button" @click="justCreated = null">关闭</button>
  </section>

  <section class="list">
    <h2 class="h-section">已存在的 Token</h2>
    <p v-if="loading" class="muted">加载中…</p>
    <table v-else-if="items.length" class="tbl">
      <thead>
        <tr>
          <th>名字</th>
          <th>前缀</th>
          <th>作用域</th>
          <th>状态</th>
          <th>过期</th>
          <th>最近使用</th>
          <th>创建</th>
          <th class="th-act">操作</th>
        </tr>
      </thead>
      <tbody>
        <tr v-for="t in items" :key="t.id">
          <td class="t-name">{{ t.name }}</td>
          <td class="prefix">{{ t.prefix }}…</td>
          <td class="dim">{{ t.scopes.join(', ') }}</td>
          <td>
            <span class="badge" :data-active="t.active">{{ t.active ? 'active' : 'revoked' }}</span>
          </td>
          <td class="dim">{{ t.expiresAt ? t.expiresAt.slice(0, 10) : '长期' }}</td>
          <td class="dim">{{ t.lastUsedAt ? t.lastUsedAt.slice(0, 10) : '从未' }}</td>
          <td class="dim">{{ t.createdAt.slice(0, 10) }}</td>
          <td class="td-act">
            <button v-if="t.active" class="op" type="button" @click="revoke(t)">撤销</button>
            <button class="op danger" type="button" @click="remove(t)">
              <Icon name="trash" :size="12" />
            </button>
          </td>
        </tr>
      </tbody>
    </table>
    <p v-else class="empty">还没有 token。先在上面生成一个。</p>
  </section>
</template>

<style scoped>
.scopes { border: 1px dashed var(--border-strong); border-radius: var(--radius); padding: 0.5rem 0.8rem; display: grid; gap: 0.3rem; margin: 0; }
.scopes legend { font-size: 0.78rem; color: var(--text-muted); padding: 0 0.3rem; }
.scope { display: flex; align-items: center; gap: 0.5rem; font-size: 0.82rem; }
.scope code { font-family: var(--font-code); }
.muted code {
  font-family: var(--font-code);
  background: var(--code-bg);
  border: 1px solid var(--border);
  padding: 0.05em 0.4em;
  border-radius: 3px;
}

.form-block {
  padding: 1rem 1.2rem;
  background: var(--bg-elev);
  border: 1px solid var(--border);
  border-radius: var(--radius);
  display: flex;
  flex-direction: column;
  gap: 0.7rem;
  margin: 0 0 1rem;
}
.h-section {
  margin: 0;
  font-family: var(--font-display);
  font-size: 0.95rem;
  font-weight: 800;
}
.form {
  display: grid;
  grid-template-columns: 1fr 200px auto;
  gap: 0.6rem;
  align-items: end;
}
@media (max-width: 720px) {
  .form { grid-template-columns: 1fr; }
}
.field {
  display: flex;
  flex-direction: column;
  gap: 0.25rem;
  font-family: var(--font-display);
}
.field label { font-size: 0.74rem; color: var(--text-soft); letter-spacing: 0.02em; }
.btn-primary { align-self: end; }
.err { font-size: 0.82rem; }

.just-created {
  margin: 0 0 1.2rem;
  padding: 0.85rem 1rem;
  background: var(--accent-soft);
  border: 1px solid var(--accent);
  border-radius: var(--radius);
  display: flex;
  flex-direction: column;
  gap: 0.55rem;
  font-family: var(--font-display);
}
.just-created header {
  display: inline-flex;
  align-items: center;
  gap: 0.35rem;
  color: var(--accent);
  font-size: 0.86rem;
}
.just-created strong { font-weight: 700; }
.token-box {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  padding: 0.55rem 0.7rem;
  background: var(--bg-elev-strong);
  border: 1px solid var(--border);
  border-radius: 6px;
}
.token-box code {
  flex: 1;
  font-family: var(--font-code);
  font-size: 0.82rem;
  word-break: break-all;
  color: var(--text);
}
.btn-text {
  align-self: flex-start;
  background: transparent;
  border: none;
  color: var(--text-soft);
  font-family: var(--font-display);
  font-size: 0.78rem;
  cursor: pointer;
}
.btn-text:hover { color: var(--accent); }

.list {
  display: flex;
  flex-direction: column;
  gap: 0.6rem;
}
.tbl {
  width: 100%;
  border-collapse: collapse;
  font-family: var(--font-display);
  font-size: 0.86rem;
}
.tbl th,
.tbl td {
  padding: 0.55rem 0.6rem;
  text-align: left;
  border-bottom: 1px dashed var(--border);
}
.tbl th {
  font-size: 0.72rem;
  letter-spacing: 0.04em;
  color: var(--text-soft);
  text-transform: uppercase;
  font-weight: 600;
  background: var(--bg-soft);
}
.t-name { font-weight: 600; }
.prefix { font-family: var(--font-code); font-size: 0.78rem; color: var(--text-soft); }
.badge {
  padding: 0.05rem 0.5rem;
  border-radius: 999px;
  border: 1px solid;
  font-size: 0.7rem;
  font-weight: 600;
}
.badge[data-active='true'] {
  color: var(--accent);
  border-color: var(--accent);
  background: var(--accent-soft);
}
.badge[data-active='false'] {
  color: var(--text-soft);
  border-color: var(--border-strong);
  border-style: dashed;
}
.dim { color: var(--text-soft); font-variant-numeric: tabular-nums; }

.th-act { width: 110px; text-align: right; }
.td-act { text-align: right; }
.op { margin-left: 0.3rem; }

.empty {
  margin-top: 1rem;
  padding: 2rem 1rem;
  border: 1px dashed var(--border);
  border-radius: var(--radius);
  text-align: center;
  font-family: var(--font-display);
  color: var(--text-soft);
}
</style>
