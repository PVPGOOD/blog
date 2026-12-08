<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { formatApiError } from '@/api/http'
import { adminCreateLink, adminCreateLinkGroup, adminDeleteLink, adminDeleteLinkGroup, adminUpdateLink, adminUpdateLinkGroup, approveLink, fetchAdminLinkGroups, fetchAdminLinks, rejectLink, type AdminLink, type AdminLinkUpsert, type LinkGroupDto, type UpsertLinkGroup, checkLink, LINK_REL_OPTIONS, fetchLinkSettings, updateLinkSettings } from '@/api/links'
import { Icon } from '@blog/common/components'
import { refreshPending } from '@/composables/usePendingCounts'
import { safeUrl, safeImageSrc } from '@blog/common'

/* ============ 数据 ============ */
const links = ref<AdminLink[]>([])
const groups = ref<LinkGroupDto[]>([])
const loading = ref(true)
const error = ref('')
/** 是否接受友链申请；null = 还没加载到 */
const applyEnabled = ref<boolean | null>(null)
const savingSettings = ref(false)

const linkFilter = ref<'all' | 'pending' | 'approved' | 'rejected'>('all')

async function loadAll() {
  loading.value = true
  error.value = ''
  try {
    const [ls, gs, settings] = await Promise.all([fetchAdminLinks(), fetchAdminLinkGroups(), fetchLinkSettings()])
    links.value = ls
    groups.value = gs
    applyEnabled.value = settings.applyEnabled
    refreshUncheckedSoon()
  } catch (e) {
    error.value = formatApiError(e)
  } finally {
    loading.value = false
  }
}
onMounted(loadAll)

/** 切换即保存：前台是否展示申请入口、申请接口是否接受都由这个开关决定 */
async function setApplyEnabled(next: boolean) {
  savingSettings.value = true
  error.value = ''
  try {
    applyEnabled.value = (await updateLinkSettings({ applyEnabled: next })).applyEnabled
  } catch (e) {
    error.value = formatApiError(e, '保存友链设置失败')
  } finally {
    savingSettings.value = false
  }
}

/** 友链按分组拆分：分组节点 + 未分组节点 */
const sectioned = computed(() => {
  // 待审核的排在各分组最前，方便处理
  const order = (a: AdminLink, b: AdminLink) =>
    Number(b.status === 'pending') - Number(a.status === 'pending') || a.sortOrder - b.sortOrder || a.name.localeCompare(b.name)
  const filteredLinks = linkFilter.value === 'all'
    ? links.value
    : links.value.filter((l) => l.status === linkFilter.value)

  const sections: Array<{ key: string; group: LinkGroupDto | null; items: AdminLink[] }> = []
  for (const g of groups.value) {
    sections.push({
      key: g.id,
      group: g,
      items: filteredLinks
        .filter((l) => l.groupId === g.id)
        .sort(order),
    })
  }
  const ungrouped = filteredLinks.filter((l) => !l.groupId)
  if (ungrouped.length) {
    sections.push({
      key: '__ungrouped__',
      group: null,
      items: ungrouped.sort(order),
    })
  }
  return sections
})

const linkCounts = computed(() => ({
  all: links.value.length,
  pending: links.value.filter((l) => l.status === 'pending').length,
  approved: links.value.filter((l) => l.status === 'approved').length,
  rejected: links.value.filter((l) => l.status === 'rejected').length,
}))

/* ============ 友链对话框 ============ */
type LinkDlgMode = 'create' | 'edit'
const linkDlg = ref<{ open: boolean; mode: LinkDlgMode; editing: AdminLink | null; presetGroupId: string | null }>({
  open: false, mode: 'create', editing: null, presetGroupId: null,
})
const linkForm = ref<AdminLinkUpsert>({
  name: '', url: '', description: '', avatarUrl: '', groupId: null,
  contactEmail: '', status: 'approved', sortOrder: 0, rel: 'follow',
})
const linkSubmitting = ref(false)
const linkDlgError = ref('')

function openCreateLink(presetGroupId: string | null = null) {
  linkDlg.value = { open: true, mode: 'create', editing: null, presetGroupId }
  linkForm.value = {
    name: '', url: '', description: '', avatarUrl: '',
    groupId: presetGroupId,
    contactEmail: '', status: 'approved', sortOrder: 0, rel: 'follow',
  }
  linkDlgError.value = ''
}

function openEditLink(l: AdminLink) {
  linkDlg.value = { open: true, mode: 'edit', editing: l, presetGroupId: null }
  linkForm.value = {
    name: l.name, url: l.url,
    description: l.description ?? '', avatarUrl: l.avatarUrl ?? '',
    groupId: l.groupId ?? null,
    contactEmail: l.contactEmail ?? '',
    status: l.status, sortOrder: l.sortOrder ?? 0,
    rel: l.rel ?? 'follow',
  }
  linkDlgError.value = ''
}

function closeLinkDlg() { if (!linkSubmitting.value) linkDlg.value.open = false }

async function submitLink() {
  if (linkSubmitting.value) return
  if (!linkForm.value.name.trim()) { linkDlgError.value = '名称不能为空'; return }
  if (!/^https?:\/\//i.test(linkForm.value.url.trim())) { linkDlgError.value = 'URL 必须 http(s) 开头'; return }
  linkSubmitting.value = true
  linkDlgError.value = ''
  try {
    const payload: AdminLinkUpsert = {
      name: linkForm.value.name.trim(),
      url: linkForm.value.url.trim(),
      description: linkForm.value.description?.trim() || undefined,
      avatarUrl: linkForm.value.avatarUrl?.trim() || undefined,
      groupId: linkForm.value.groupId || null,
      contactEmail: linkForm.value.contactEmail?.trim() || undefined,
      status: linkForm.value.status,
      sortOrder: Number(linkForm.value.sortOrder ?? 0),
      rel: linkForm.value.rel ?? 'follow',
    }
    if (linkDlg.value.mode === 'edit' && linkDlg.value.editing) {
      const updated = await adminUpdateLink(linkDlg.value.editing.id, payload)
      const idx = links.value.findIndex((x) => x.id === updated.id)
      if (idx >= 0) links.value[idx] = updated
    } else {
      const created = await adminCreateLink(payload)
      links.value.unshift(created)
      refreshUncheckedSoon()
    }
    linkDlg.value.open = false
  } catch (e) {
    linkDlgError.value = formatApiError(e, '保存失败')
  } finally {
    linkSubmitting.value = false
  }
}

const checking = ref<Record<string, boolean>>({})
async function runCheck(l: AdminLink) {
  if (checking.value[l.id]) return
  checking.value[l.id] = true
  try { Object.assign(l, await checkLink(l.id)) }
  catch (e) { error.value = formatApiError(e, '检查失败') }
  finally { checking.value[l.id] = false }
}

function healthText(l: AdminLink): { text: string; state: 'ok' | 'bad' | 'none' } {
  const h = l.health
  if (!h) return { text: '检查中…', state: 'none' }
  const ok = h.status >= 200 && h.status < 400
  if (ok) return { text: `可访问 ${h.status}`, state: 'ok' }
  const failures = h.consecutiveFailures ?? 0
  return { text: (h.error ?? `异常 ${h.status}`) + (failures > 1 ? `（连续 ${failures} 次）` : ''), state: 'bad' }
}

function healthTitle(l: AdminLink): string {
  const h = l.health
  if (!h) return '提交后会自动检查'
  const lines = [`检查于 ${new Date(h.checkedAt).toLocaleString('zh-CN')}，之后每天自动检查`]
  if (h.finalUrl && h.finalUrl.replace(/\/$/, '') !== l.url.replace(/\/$/, '')) lines.push(`实际到达：${h.finalUrl}`)
  return lines.join('\n')
}

/** 列表头像：本站缓存的优先（不向外站发请求），其次手动填写的头像、自动识别的站点图标；加载失败回退到首字母 */
const brokenAvatar = ref<Record<string, boolean>>({})
const avatarOf = (l: AdminLink) => l.cachedAvatarUrl || l.avatarUrl || l.siteIconUrl || ''

/**
 * 未通过的申请，头像地址由申请者控制：自动加载等于让对方拿到你打开后台时的 IP（追踪像素）。
 * 待审核 / 已拒绝的条目先显示首字母，点击才加载；所有外站图片都不带 Referer。
 */
const revealedAvatar = ref<Record<string, boolean>>({})
const avatarAllowed = (l: AdminLink) => !!l.cachedAvatarUrl || l.status === 'approved' || revealedAvatar.value[l.id] === true

/** 新提交 / 新添加的友链会在后台立即检查，稍后自动刷新一次拿到检查结果和头像 */
let refreshTimer: ReturnType<typeof setTimeout> | undefined
function refreshUncheckedSoon() {
  clearTimeout(refreshTimer)
  if (!links.value.some((l) => !l.health && Date.now() - new Date(l.createdAt).getTime() < 5 * 60_000)) return
  refreshTimer = setTimeout(async () => {
    try {
      const fresh = await fetchAdminLinks()
      for (const l of links.value) {
        const f = fresh.find((x) => x.id === l.id)
        if (f && !l.health && f.health) Object.assign(l, { health: f.health, siteIconUrl: f.siteIconUrl, cachedAvatarUrl: f.cachedAvatarUrl, suspension: f.suspension })
      }
    } catch { /* 下次打开页面再看 */ }
  }, 8000)
}
onBeforeUnmount(() => clearTimeout(refreshTimer))

const REL_LABEL: Record<string, string> = { follow: '正常关注', nofollow: 'nofollow', sponsored: 'sponsored', ugc: 'ugc' }

async function approve(l: AdminLink) {
  try { Object.assign(l, await approveLink(l.id)); refreshPending() }
  catch (e) { error.value = formatApiError(e) }
}
async function reject(l: AdminLink) {
  try { Object.assign(l, await rejectLink(l.id)); refreshPending() }
  catch (e) { error.value = formatApiError(e) }
}
async function onDeleteLink(l: AdminLink) {
  if (!confirm(`确认删除友链「${l.name}」？`)) return
  try {
    await adminDeleteLink(l.id)
    refreshPending()
    links.value = links.value.filter((x) => x.id !== l.id)
  } catch (e) {
    error.value = formatApiError(e)
  }
}

/* ============ 分组对话框 ============ */
const groupDlg = ref<{ open: boolean; editing: LinkGroupDto | null }>({ open: false, editing: null })
const groupForm = ref<UpsertLinkGroup>({ name: '', description: '', coverImageUrl: '', sortOrder: 0 })
const groupSubmitting = ref(false)
const groupDlgError = ref('')

function openCreateGroup() {
  groupDlg.value = { open: true, editing: null }
  groupForm.value = { name: '', description: '', coverImageUrl: '', sortOrder: 0 }
  groupDlgError.value = ''
}
function openEditGroup(g: LinkGroupDto) {
  groupDlg.value = { open: true, editing: g }
  groupForm.value = {
    name: g.name,
    description: g.description ?? '',
    coverImageUrl: g.coverImageUrl ?? '',
    sortOrder: g.sortOrder,
  }
  groupDlgError.value = ''
}
function closeGroupDlg() { if (!groupSubmitting.value) groupDlg.value.open = false }

async function submitGroup() {
  if (groupSubmitting.value) return
  if (!groupForm.value.name.trim()) { groupDlgError.value = '分组名不能为空'; return }
  groupSubmitting.value = true
  groupDlgError.value = ''
  try {
    const payload: UpsertLinkGroup = {
      name: groupForm.value.name.trim(),
      description: groupForm.value.description?.trim() || undefined,
      coverImageUrl: groupForm.value.coverImageUrl?.trim() || undefined,
      sortOrder: Number(groupForm.value.sortOrder ?? 0),
    }
    if (groupDlg.value.editing) {
      const updated = await adminUpdateLinkGroup(groupDlg.value.editing.id, payload)
      const idx = groups.value.findIndex((g) => g.id === updated.id)
      if (idx >= 0) groups.value[idx] = updated
    } else {
      const created = await adminCreateLinkGroup(payload)
      groups.value.push(created)
    }
    groups.value.sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name))
    groupDlg.value.open = false
  } catch (e) {
    groupDlgError.value = formatApiError(e, '保存失败')
  } finally {
    groupSubmitting.value = false
  }
}

async function onDeleteGroup(g: LinkGroupDto) {
  if (g.linkCount > 0) {
    const reassignTo = prompt(
      `分组「${g.name}」下还有 ${g.linkCount} 个友链。\n\n` +
      `想把它们迁到哪个分组？输入分组 ID（或留空 → 设为未分组）：\n\n` +
      groups.value.filter((x) => x.id !== g.id).map((x) => `  ${x.name}\n  ${x.id}`).join('\n')
    )
    if (reassignTo === null) return
    try {
      await adminDeleteLinkGroup(g.id, reassignTo.trim() || undefined)
      await loadAll()
    } catch (e) {
      error.value = formatApiError(e)
    }
    return
  }
  if (!confirm(`确认删除空分组「${g.name}」？`)) return
  try {
    await adminDeleteLinkGroup(g.id)
    groups.value = groups.value.filter((x) => x.id !== g.id)
  } catch (e) {
    error.value = formatApiError(e)
  }
}
</script>

<template>
  <header class="head">
    <div class="head-row">
      <div>
        <h1 class="title">友链</h1>
        <p class="muted">访客在 /links 申请；这里管理分组、添加 / 审核 / 排序友链。</p>
      </div>
      <div class="head-ops">
        <button class="btn-ghost" type="button" @click="openCreateGroup">
          <Icon name="folder" :size="13" />
          新建分组
        </button>
        <button class="btn-primary" type="button" @click="openCreateLink(null)">
          <Icon name="check" :size="13" />
          添加友链
        </button>
      </div>
    </div>

    <label v-if="applyEnabled !== null" class="toggle-row apply-switch">
      <span>
        <strong>接受友链申请</strong>
        <small>开启后访客可以在 <code>/links</code> 提交申请；关闭后前台不显示申请入口，直接调用接口也会被拒绝。已通过的友链照常展示。</small>
      </span>
      <input
        type="checkbox"
        class="toggle"
        :checked="applyEnabled"
        :disabled="savingSettings"
        @change="setApplyEnabled(($event.target as HTMLInputElement).checked)"
      />
    </label>

    <nav class="filters" aria-label="状态筛选">
      <button v-for="f in (['all','pending','approved','rejected'] as const)" :key="f"
        class="filter" :class="{ active: linkFilter === f }"
        type="button" @click="linkFilter = f"
      >
        {{ {
          all: '全部',
          pending: '待审核',
          approved: '已通过',
          rejected: '已拒绝',
        }[f] }}
        <span class="filter-count">{{ linkCounts[f] }}</span>
      </button>
    </nav>
  </header>

  <p v-if="loading" class="muted">加载中…</p>
  <p v-else-if="error" class="err">{{ error }}</p>

  <template v-else>
    <!-- ============ 分组卡片：标题/描述/封面/操作 ============ -->
    <section class="groups-grid">
      <article v-for="g in groups" :key="g.id" class="group-card">
        <div class="g-cover">
          <img decoding="async" v-if="g.coverImageUrl" :src="safeImageSrc(g.coverImageUrl)" :alt="g.name" />
          <div v-else class="g-cover-fallback">{{ g.name[0]?.toUpperCase() ?? '?' }}</div>
        </div>
        <div class="g-body">
          <header class="g-head">
            <h3 class="g-name">{{ g.name }}</h3>
            <span class="g-count">{{ g.linkCount }}</span>
          </header>
          <p v-if="g.description" class="g-desc">{{ g.description }}</p>
          <p v-else class="g-desc dim">（无描述）</p>
          <div class="g-ops">
            <button class="op" type="button" @click="openCreateLink(g.id)">
              <Icon name="check" :size="11" /> 添加友链
            </button>
            <button class="op" type="button" @click="openEditGroup(g)">编辑</button>
            <button class="op danger" type="button" @click="onDeleteGroup(g)">
              <Icon name="trash" :size="11" />
            </button>
          </div>
        </div>
      </article>
      <button v-if="!groups.length" class="empty-card" type="button" @click="openCreateGroup">
        <Icon name="folder" :size="22" />
        <span>还没有分组</span>
        <span class="dim">点这里新建一个，把友链归类显示</span>
      </button>
    </section>

    <!-- ============ 按分组分块的友链列表 ============ -->
    <section v-for="sec in sectioned" :key="sec.key" class="section">
      <header class="sec-head">
        <h2 class="sec-title">
          <Icon :name="sec.group ? 'folder' : 'link'" :size="14" />
          {{ sec.group?.name ?? '未分组' }}
          <span class="dim">· {{ sec.items.length }} 个友链</span>
        </h2>
      </header>

      <p v-if="!sec.items.length" class="sec-empty">该分组下暂无友链。</p>

      <div v-else class="list">
        <article v-for="l in sec.items" :key="l.id" class="row" :data-status="l.status">
          <div class="left">
            <img
              v-if="avatarOf(l) && avatarAllowed(l) && !brokenAvatar[l.id]"
              decoding="async"
              class="avatar"
              referrerpolicy="no-referrer"
              :src="safeImageSrc(avatarOf(l))"
              :alt="l.name"
              :title="(l.avatarUrl ? '手动填写的头像' : '自动获取的站点图标') + (l.cachedAvatarUrl ? '（已缓存到本站）' : '')"
              @error="brokenAvatar[l.id] = true"
            />
            <button
              v-else-if="avatarOf(l) && !avatarAllowed(l)"
              type="button"
              class="avatar avatar-fallback avatar-locked"
              title="外站头像未加载：点击加载（会向对方站点暴露你当前的 IP）"
              @click="revealedAvatar[l.id] = true"
            >{{ (l.name[0] ?? '?').toUpperCase() }}</button>
            <div v-else class="avatar avatar-fallback">{{ (l.name[0] ?? '?').toUpperCase() }}</div>
          </div>
          <div class="body">
            <header class="meta">
              <span class="badge" :data-status="l.status">{{ l.status }}</span>
              <a class="name" :href="safeUrl(l.url)" target="_blank" rel="noopener">{{ l.name }}</a>
              <span class="dim">·</span>
              <span class="url">{{ l.url }}</span>
            </header>
            <p v-if="l.description" class="desc">{{ l.description }}</p>
            <footer class="extra">
              <span class="chip" :title="LINK_REL_OPTIONS.find((o) => o.value === l.rel)?.hint">rel: {{ REL_LABEL[l.rel] ?? l.rel }}</span>
              <span
                v-if="l.suspension"
                class="chip suspended"
                :title="`${new Date(l.suspension.at).toLocaleString('zh-CN')} 起前台已自动隐藏；恢复正常后会自动重新展示。对方换了域名的话，把网址改成新地址即可`"
              >已自动隐藏：{{ l.suspension.reason }}</span>
              <span class="chip health" :data-state="healthText(l).state" :title="healthTitle(l)">{{ healthText(l).text }}</span>
              <span v-if="!l.avatarUrl && l.siteIconUrl" class="chip dim" :title="l.siteIconUrl">头像自动获取</span>
              <span class="chip">排序 {{ l.sortOrder ?? 0 }}</span>
              <span v-if="l.contactEmail" class="chip dim">{{ l.contactEmail }}</span>
              <span v-if="l.applyMessage" class="chip dim">"{{ l.applyMessage }}"</span>
              <span class="chip dim">{{ l.createdAt.slice(0, 10) }}</span>
            </footer>
            <div class="ops">
              <button class="op" type="button" @click="openEditLink(l)">
                <Icon name="check" :size="11" /> 编辑
              </button>
              <button class="op" type="button" :disabled="checking[l.id]" @click="runCheck(l)">{{ checking[l.id] ? '检查中…' : '检查' }}</button>
              <button v-if="l.status !== 'approved'" class="op" type="button" @click="approve(l)">通过</button>
              <button v-if="l.status !== 'rejected'" class="op" type="button" @click="reject(l)">拒绝</button>
              <button class="op danger" type="button" @click="onDeleteLink(l)">
                <Icon name="trash" :size="11" />
              </button>
            </div>
          </div>
        </article>
      </div>
    </section>
  </template>

  <!-- ============ 友链对话框 ============ -->
  <Transition name="fade">
    <div v-if="linkDlg.open" class="mask" @click.self="closeLinkDlg">
      <section class="dialog">
        <header class="d-head">
          <h2 class="d-title">{{ linkDlg.mode === 'edit' ? `编辑：${linkDlg.editing?.name}` : '添加友链' }}</h2>
          <button class="d-close" type="button" @click="closeLinkDlg" title="关闭">
            <Icon name="reset" :size="14" />
          </button>
        </header>
        <div class="d-body">
          <div class="grid2">
            <label class="field">
              <span>名称 *</span>
              <input v-model="linkForm.name" type="text" maxlength="80" />
            </label>
            <label class="field">
              <span>状态</span>
              <select v-model="linkForm.status">
                <option value="approved">已通过</option>
                <option value="pending">待审核</option>
                <option value="rejected">已拒绝</option>
              </select>
            </label>
          </div>
          <label class="field">
            <span>URL *</span>
            <input v-model="linkForm.url" type="url" placeholder="https://" maxlength="512" />
          </label>
          <label class="field">
            <span>描述（可选）</span>
            <input v-model="linkForm.description" type="text" maxlength="500" />
          </label>
          <div class="grid2">
            <label class="field">
              <span>头像 URL（可选）</span>
              <input v-model="linkForm.avatarUrl" type="url" :placeholder="linkDlg.editing?.siteIconUrl || 'https://'" maxlength="512" />
              <small class="field-hint">留空则自动使用对方网站的图标</small>
            </label>
            <label class="field">
              <span>排序（小靠前）</span>
              <input v-model.number="linkForm.sortOrder" type="number" min="0" max="9999" />
            </label>
          </div>
          <div class="grid2">
            <label class="field">
              <span>分组</span>
              <select v-model="linkForm.groupId">
                <option :value="null">— 未分组 —</option>
                <option v-for="g in groups" :key="g.id" :value="g.id">{{ g.name }}</option>
              </select>
            </label>
            <label class="field">
              <span>联系邮箱（可选）</span>
              <input v-model="linkForm.contactEmail" type="email" maxlength="254" />
            </label>
          </div>
          <label class="field">
            <span>链接属性 rel</span>
            <select v-model="linkForm.rel">
              <option v-for="o in LINK_REL_OPTIONS" :key="o.value" :value="o.value">{{ o.label }}</option>
            </select>
            <small class="field-hint">{{ LINK_REL_OPTIONS.find((o) => o.value === linkForm.rel)?.hint }}</small>
          </label>
          <p v-if="linkDlgError" class="d-err">{{ linkDlgError }}</p>
        </div>
        <footer class="d-foot">
          <button class="btn-ghost" type="button" :disabled="linkSubmitting" @click="closeLinkDlg">取消</button>
          <button class="btn-primary" type="button" :disabled="linkSubmitting" @click="submitLink">
            <Icon name="check" :size="13" />
            {{ linkSubmitting ? '保存中…' : '保存' }}
          </button>
        </footer>
      </section>
    </div>
  </Transition>

  <!-- ============ 分组对话框 ============ -->
  <Transition name="fade">
    <div v-if="groupDlg.open" class="mask" @click.self="closeGroupDlg">
      <section class="dialog">
        <header class="d-head">
          <h2 class="d-title">{{ groupDlg.editing ? `编辑分组：${groupDlg.editing.name}` : '新建分组' }}</h2>
          <button class="d-close" type="button" @click="closeGroupDlg" title="关闭">
            <Icon name="reset" :size="14" />
          </button>
        </header>
        <div class="d-body">
          <div class="grid2">
            <label class="field">
              <span>分组名 *</span>
              <input v-model="groupForm.name" type="text" maxlength="60" />
            </label>
            <label class="field">
              <span>排序（小靠前）</span>
              <input v-model.number="groupForm.sortOrder" type="number" min="0" max="9999" />
            </label>
          </div>
          <label class="field">
            <span>分组描述</span>
            <input v-model="groupForm.description" type="text" maxlength="500" />
          </label>
          <label class="field">
            <span>分组封面图 URL</span>
            <input v-model="groupForm.coverImageUrl" type="url" placeholder="https://" maxlength="512" />
          </label>
          <p v-if="groupDlgError" class="d-err">{{ groupDlgError }}</p>
        </div>
        <footer class="d-foot">
          <button class="btn-ghost" type="button" :disabled="groupSubmitting" @click="closeGroupDlg">取消</button>
          <button class="btn-primary" type="button" :disabled="groupSubmitting" @click="submitGroup">
            <Icon name="check" :size="13" />
            {{ groupSubmitting ? '保存中…' : '保存' }}
          </button>
        </footer>
      </section>
    </div>
  </Transition>
</template>

<style scoped>
.apply-switch { margin: 0 0 1rem; }
.head-row {
  display: flex; align-items: center; justify-content: space-between;
  gap: 0.6rem; flex-wrap: wrap;
}
.head-ops { display: inline-flex; gap: 0.4rem; flex-wrap: wrap; }
.muted { font-family: var(--font-display); font-size: 0.85rem; color: var(--text-muted); margin: 0; }

.filters { display: flex; gap: 0.4rem; margin-top: 1rem; flex-wrap: wrap; }
.filter {
  padding: 0.3rem 0.85rem;
  background: transparent;
  border: 1px dashed var(--border-strong);
  border-radius: 999px;
  color: var(--text-muted);
  font-family: var(--font-display); font-size: 0.78rem;
  cursor: pointer; display: inline-flex; align-items: center; gap: 0.4rem;
}
.filter:hover { color: var(--accent); border-color: var(--accent); }
.filter.active { color: var(--accent); border-color: var(--accent); border-style: solid; background: var(--accent-soft); font-weight: 600; }
.filter-count {
  font-size: 0.7rem; padding: 0 0.4rem; border-radius: 999px;
  background: var(--bg-elev-strong); color: var(--text-soft); font-variant-numeric: tabular-nums;
}
.filter.active .filter-count { background: var(--accent); color: var(--on-accent); }

/* ============ 分组卡片 ============ */
.groups-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(280px, 1fr));
  gap: 0.85rem;
  margin: 0 0 1.4rem;
}
.group-card {
  display: grid;
  grid-template-columns: 88px 1fr;
  gap: 0.75rem;
  padding: 0.75rem;
  background: var(--bg-elev);
  border: 1px solid var(--border);
  border-radius: var(--radius);
  font-family: var(--font-display);
}
.g-cover {
  width: 88px; height: 88px;
  border-radius: 8px; overflow: hidden;
  background: var(--bg-soft); border: 1px solid var(--border);
}
.g-cover img { width: 100%; height: 100%; object-fit: cover; }
.g-cover-fallback {
  width: 100%; height: 100%;
  display: inline-flex; align-items: center; justify-content: center;
  font-size: 1.6rem; font-weight: 800; color: var(--accent); letter-spacing: -0.04em;
}
.g-body { display: flex; flex-direction: column; gap: 0.25rem; min-width: 0; }
.g-head { display: flex; align-items: baseline; justify-content: space-between; gap: 0.4rem; }
.g-name { margin: 0; font-size: 0.95rem; font-weight: 700; color: var(--text); }
.g-count {
  font-size: 0.72rem; padding: 0.05rem 0.5rem;
  border-radius: 999px;
  background: var(--accent-soft); color: var(--accent);
  font-variant-numeric: tabular-nums;
}
.g-desc {
  margin: 0; font-size: 0.8rem; line-height: 1.6;
  color: var(--text-muted);
  display: -webkit-box; -webkit-line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden;
}
.g-desc.dim { color: var(--text-soft); font-style: italic; }
.g-ops { margin-top: auto; display: inline-flex; gap: 0.3rem; flex-wrap: wrap; }

.empty-card {
  grid-column: span 1;
  display: inline-flex; flex-direction: column; align-items: center; justify-content: center;
  gap: 0.3rem;
  padding: 2rem 1rem;
  border: 1px dashed var(--border-strong); border-radius: var(--radius);
  background: transparent; color: var(--text-muted);
  font-family: var(--font-display); font-size: 0.9rem; cursor: pointer;
  transition: all var(--transition);
}
.empty-card:hover { color: var(--accent); border-color: var(--accent); border-style: solid; }
.empty-card .dim { font-size: 0.78rem; color: var(--text-soft); }

/* ============ 分组分块的友链列表 ============ */
.section { margin: 0 0 1.4rem; }
.sec-head { margin: 0 0 0.7rem; padding-bottom: 0.4rem; border-bottom: 1px dashed var(--border); }
.sec-title {
  margin: 0; font-family: var(--font-display); font-size: 0.95rem; font-weight: 800;
  display: inline-flex; align-items: center; gap: 0.45rem; color: var(--text);
}
.sec-title .dim { color: var(--text-soft); font-weight: 500; font-size: 0.78rem; }
.sec-empty { margin: 0.4rem 0 0; color: var(--text-soft); font-size: 0.82rem; font-family: var(--font-display); }

.list { display: flex; flex-direction: column; gap: 0.5rem; }
.row {
  display: grid; grid-template-columns: 56px 1fr; gap: 0.85rem;
  padding: 0.7rem 0.95rem;
  background: var(--bg-elev); border: 1px solid var(--border); border-radius: var(--radius);
  font-family: var(--font-display);
}
.row[data-status='pending'] { border-color: var(--border-strong); border-style: dashed; }
.avatar {
  width: 48px; height: 48px; border-radius: 8px;
  object-fit: cover; background: var(--bg-soft); border: 1px solid var(--border);
}
.avatar-fallback {
  display: inline-flex; align-items: center; justify-content: center;
  font-weight: 700; color: var(--accent);
}
.avatar-locked {
  padding: 0;
  font: inherit; font-weight: 700;
  border-style: dashed;
  cursor: pointer;
}
.avatar-locked:hover { border-color: var(--accent); }
.body { display: flex; flex-direction: column; gap: 0.3rem; min-width: 0; }
.meta { display: flex; align-items: center; flex-wrap: wrap; gap: 0.4rem; font-size: 0.85rem; }
.badge {
  padding: 0.05rem 0.5rem; border: 1px solid; border-radius: 999px;
  font-size: 0.7rem; font-weight: 600; text-transform: uppercase; letter-spacing: 0.04em;
}
.badge[data-status='approved'] { color: var(--accent); border-color: var(--accent); background: var(--accent-soft); }
.badge[data-status='pending']  { color: var(--warn); border-color: var(--warn); background: var(--warn-soft); }
.badge[data-status='rejected'] { color: var(--danger); border-color: var(--danger); background: var(--danger-soft); }
.name { color: var(--text); font-weight: 700; }
.name:hover { color: var(--accent); }
.url { color: var(--text-soft); font-family: var(--font-code); font-size: 0.78rem; word-break: break-all; }
.dim { opacity: 0.5; }
.desc { margin: 0; font-size: 0.84rem; color: var(--text-muted); line-height: 1.6; }
.extra { display: flex; flex-wrap: wrap; gap: 0.3rem; }
.chip {
  font-size: 0.7rem; padding: 0.05rem 0.5rem;
  border: 1px solid var(--border); border-radius: 999px;
  color: var(--text-soft); background: var(--bg-soft);
}

.ops { display: inline-flex; gap: 0.3rem; margin-top: 0.2rem; flex-wrap: wrap; }

/* ============ 对话框 ============ */
.mask {
  position: fixed; inset: 0; z-index: 900;
  background: rgba(0, 0, 0, 0.45); backdrop-filter: blur(4px);
  display: flex; align-items: center; justify-content: center;
}
.dialog {
  width: min(620px, 96vw); max-height: 90vh; overflow-y: auto;
  background: var(--bg);
  border: 1px solid var(--border-strong);
  border-radius: var(--radius);
  font-family: var(--font-display);
  box-shadow: var(--shadow-lg);
}
.d-head { display: flex; align-items: center; justify-content: space-between; padding: 0.85rem 1.1rem; border-bottom: 1px dashed var(--border); }
.d-title { margin: 0; font-size: 1rem; font-weight: 700; color: var(--text); }
.d-close {
  display: inline-flex; align-items: center; justify-content: center;
  width: 30px; height: 30px; border-radius: 8px;
  background: transparent; border: 1px solid var(--border); color: var(--text-muted); cursor: pointer;
}
.d-close:hover { color: var(--accent); border-color: var(--accent); }

.d-body { padding: 0.95rem 1.1rem; display: flex; flex-direction: column; gap: 0.7rem; }
.grid2 { display: grid; grid-template-columns: 1fr 1fr; gap: 0.7rem; }
@media (max-width: 540px) { .grid2 { grid-template-columns: 1fr; } }
.field { display: flex; flex-direction: column; gap: 0.3rem; }
.field span {
  font-size: 0.74rem; letter-spacing: 0.04em;
  color: var(--text-soft); text-transform: uppercase;
}
.d-err { color: var(--danger); font-size: 0.82rem; margin: 0; }

.d-foot { display: flex; gap: 0.5rem; justify-content: flex-end; padding: 0.7rem 1.1rem; border-top: 1px dashed var(--border); }

.fade-enter-active, .fade-leave-active { transition: opacity 200ms ease; }
.fade-enter-from, .fade-leave-to { opacity: 0; }

.chip.health[data-state='ok'] { color: #1e8e3e; }
.chip.health[data-state='bad'] { color: var(--danger); }
.chip.suspended { color: var(--danger); border-color: color-mix(in srgb, var(--danger) 40%, transparent); }
:root[data-theme='dark'] .chip.health[data-state='ok'] { color: #81c995; }
.field-hint { font-size: 0.72rem; color: var(--text-soft); }
</style>
