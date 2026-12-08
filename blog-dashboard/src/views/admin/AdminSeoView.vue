<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { formatApiError } from '@/api/http'
import { fetchIndexNowStatus, fetchSeoDiagnostics, submitIndexNow, type IndexNowStatus, type SeoDiagnostics } from '@/api/seo'
import { fetchSiteSettings, updateSiteSettings, type SiteSettingsDto } from '@/api/site'
import { Icon } from '@blog/common/components'
/** 站点文件（sitemap / rss / robots）都在站点主机上，由边缘函数代理到后端 */
const siteBase = (import.meta.env.VITE_SITE_URL || '').replace(/\/$/, '')

/**
 * SEO 专栏：把"诊断 + 开关 + 验证 meta + 索引指南" 集中在一页。
 * 与流量分析（AdminAnalyticsView）解耦。
 */

const settings = ref<SiteSettingsDto | null>(null)
const diag = ref<SeoDiagnostics | null>(null)
const loading = ref(true)
const submitting = ref(false)
const error = ref('')
const flash = ref('')

async function loadAll() {
  loading.value = true
  error.value = ''
  try {
    const [s, d, n] = await Promise.all([fetchSiteSettings(), fetchSeoDiagnostics(), fetchIndexNowStatus().catch(() => null)])
    settings.value = s
    diag.value = d
    indexNow.value = n
    indexNowSavedKey.value = s.indexNowKey ?? null
  } catch (e) {
    error.value = formatApiError(e)
  } finally {
    loading.value = false
  }
}

onMounted(loadAll)

async function save() {
  if (!settings.value || submitting.value) return
  submitting.value = true
  error.value = ''
  try {
    const next = await updateSiteSettings({
      seoEnabled: settings.value.seoEnabled,
      sitemapEnabled: settings.value.sitemapEnabled,
      rssEnabled: settings.value.rssEnabled,
      rssFullContent: settings.value.rssFullContent,
      siteUrl: settings.value.siteUrl,
      googleSiteVerification: settings.value.googleSiteVerification ?? null,
      bingSiteVerification: settings.value.bingSiteVerification ?? null,
      indexNowKey: settings.value.indexNowKey?.trim() || null,
    }, settings.value.version)
    const keyChanged = (next.indexNowKey ?? null) !== indexNowSavedKey.value
    settings.value = next
    indexNowSavedKey.value = next.indexNowKey ?? null
    flash.value = '已保存'
    // 同步刷新诊断（开关变化会让健康分变化）
    diag.value = await fetchSeoDiagnostics()
    indexNow.value = await fetchIndexNowStatus(keyChanged && !!next.indexNowKey).catch(() => indexNow.value)
    setTimeout(() => (flash.value = ''), 1800)
  } catch (e) {
    error.value = formatApiError(e, '保存失败')
  } finally {
    submitting.value = false
  }
}

/* ============ IndexNow ============ */
const indexNow = ref<IndexNowStatus | null>(null)
const indexNowBusy = ref<'' | 'verify' | 'all' | 'paths' | 'refresh'>('')
const indexNowMsg = ref<{ kind: 'ok' | 'err'; text: string } | null>(null)
const indexNowPaths = ref('')
/** 服务器上已保存的密钥（判断表单里的密钥是否还没保存） */
const indexNowSavedKey = ref<string | null>(null)
const keyUnsaved = computed(() => (settings.value?.indexNowKey?.trim() || null) !== indexNowSavedKey.value)

/** 生成 32 位十六进制密钥（IndexNow 要求 8-128 位字母、数字或 -） */
function generateIndexNowKey() {
  if (!settings.value) return
  const bytes = crypto.getRandomValues(new Uint8Array(16))
  settings.value.indexNowKey = Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('')
}

async function indexNowAction(kind: 'verify' | 'all' | 'paths' | 'refresh') {
  if (indexNowBusy.value) return
  indexNowBusy.value = kind
  indexNowMsg.value = null
  try {
    if (kind === 'all' || kind === 'paths') {
      let paths: string[] | undefined
      if (kind === 'paths') {
        paths = toSitePaths(indexNowPaths.value)
        if (!paths.length) throw new Error('请填写要推送的地址，每行一个')
      }
      const r = await submitIndexNow(paths)
      if (r.error) throw new Error(r.error)
      indexNowMsg.value = { kind: 'ok', text: `已加入推送队列：${r.submitted} 个地址，结果稍后显示在下方记录里` }
      if (kind === 'paths') indexNowPaths.value = ''
      setTimeout(() => void refreshIndexNow(), 2500)
    }
    indexNow.value = await fetchIndexNowStatus(kind === 'verify')
  } catch (e) {
    indexNowMsg.value = { kind: 'err', text: formatApiError(e) }
  } finally {
    indexNowBusy.value = ''
  }
}

async function refreshIndexNow() {
  try {
    const next = await fetchIndexNowStatus()
    if (indexNow.value) next.keyCheck = indexNow.value.keyCheck
    indexNow.value = next
  } catch { /* 手动刷新即可 */ }
}

/** 每行一个地址：完整网址（本站）或站内路径，统一转成路径 */
function toSitePaths(text: string): string[] {
  const base = settings.value?.siteUrl?.replace(/\/$/, '') ?? ''
  const out: string[] = []
  for (const raw of text.split('\n')) {
    const line = raw.trim()
    if (!line) continue
    let path = line
    if (/^https?:/i.test(line)) {
      if (!base || !line.startsWith(base)) throw new Error(`不是本站地址：${line}`)
      path = line.slice(base.length) || '/'
    }
    if (!path.startsWith('/')) path = `/${path}`
    if (!out.includes(path)) out.push(path)
  }
  return out
}

const TRIGGER_LABEL: Record<string, string> = { manual: '手动', content: '文章变化' }
const fmtTime = (iso: string) => new Date(iso).toLocaleString('zh-CN', { month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit' })

/** 分组：把诊断条目按 category 拆开，方便分块渲染 */
const grouped = computed(() => {
  const cats: Array<{ key: string; label: string; items: SeoDiagnostics['items'] }> = [
    { key: 'basics', label: '基础', items: [] },
    { key: 'content', label: '内容', items: [] },
    { key: 'indexing', label: '索引', items: [] },
    { key: 'verification', label: '站点验证', items: [] },
  ]
  if (!diag.value) return cats
  for (const it of diag.value.items) {
    const cat = cats.find((c) => c.key === it.category) ?? cats[cats.length - 1]
    cat.items.push(it)
  }
  return cats
})

/** 健康分配色 */
const scoreColor = computed(() => {
  const s = diag.value?.healthScore ?? 0
  if (s >= 90) return 'var(--accent)'
  if (s >= 70) return 'var(--warn)'
  return 'var(--danger)'
})

const scoreLevel = computed(() => {
  const s = diag.value?.healthScore ?? 0
  if (s >= 90) return '优秀'
  if (s >= 75) return '良好'
  if (s >= 60) return '及格'
  return '需要改进'
})

const STATUS_ICON: Record<string, string> = { ok: '✓', warn: '!', fail: '×', info: 'i' }
function icon(s: string): string { return STATUS_ICON[s] ?? '·' }

/* 诊断紧凑视图：问题在前，已通过的项默认折叠 */
const STATUS_ORDER: Record<string, number> = { fail: 0, warn: 1, info: 2, ok: 3 }
const SEVERITY_LABEL: Record<string, string> = { high: '高', medium: '中', low: '低' }
const expanded = ref<Record<string, boolean>>({})

function problems(items: SeoDiagnostics['items']) {
  return items.filter((i) => i.status !== 'ok').sort((a, b) => (STATUS_ORDER[a.status] ?? 9) - (STATUS_ORDER[b.status] ?? 9))
}
function passed(items: SeoDiagnostics['items']) {
  return items.filter((i) => i.status === 'ok')
}
function countBy(items: SeoDiagnostics['items'], status: string) {
  return items.filter((i) => i.status === status).length
}
</script>

<template>
  <header class="head">
    <h1 class="title">SEO</h1>
    <p class="muted">站点搜索引擎优化：开关、健康分、诊断与索引指南。</p>
  </header>

  <p v-if="loading" class="muted">加载中…</p>
  <p v-else-if="error" class="err">{{ error }}</p>

  <template v-else>
    <!-- ============ 顶部：健康分 + 计数 ============ -->
    <section class="hero">
      <div class="score-card">
        <div class="score" :style="{ color: scoreColor }">{{ diag?.healthScore ?? 0 }}</div>
        <div class="score-meta">
          <div class="score-label">健康分</div>
          <div class="score-level" :style="{ color: scoreColor }">{{ scoreLevel }}</div>
          <div class="score-total">共 {{ diag?.summary.total ?? 0 }} 项检查</div>
        </div>
      </div>

      <div class="counts">
        <div class="count-cell ok">
          <span class="count-num">{{ diag?.summary.ok ?? 0 }}</span>
          <span class="count-label">通过</span>
        </div>
        <div class="count-cell warn">
          <span class="count-num">{{ diag?.summary.warn ?? 0 }}</span>
          <span class="count-label">警告</span>
        </div>
        <div class="count-cell fail">
          <span class="count-num">{{ diag?.summary.fail ?? 0 }}</span>
          <span class="count-label">失败</span>
        </div>
        <div class="count-cell info">
          <span class="count-num">{{ diag?.summary.info ?? 0 }}</span>
          <span class="count-label">提示</span>
        </div>
      </div>
    </section>

    <!-- ============ 站点设置（开关） ============ -->
    <section class="card-block">
      <header class="block-head">
        <h2 class="h-section">站点设置</h2>
        <span v-if="flash" class="flash">{{ flash }}</span>
      </header>

      <div v-if="settings" class="settings-grid">
        <label class="toggle-row">
          <span>
            <strong>SEO 总开关</strong>
            <small>关闭后 sitemap / rss 不输出，搜索引擎暂时停止收录新内容</small>
          </span>
          <input v-model="settings.seoEnabled" type="checkbox" class="toggle" />
        </label>

        <label class="toggle-row">
          <span>
            <strong>Sitemap</strong>
            <small>输出 <code>/sitemap.xml</code>，提交给 GSC / Bing Webmaster</small>
          </span>
          <input v-model="settings.sitemapEnabled" type="checkbox" class="toggle" />
        </label>

        <label class="toggle-row">
          <span>
            <strong>RSS</strong>
            <small>输出 <code>/rss.xml</code>，订阅器读取</small>
          </span>
          <input v-model="settings.rssEnabled" type="checkbox" class="toggle" />
        </label>

        <label class="toggle-row">
          <span>
            <strong>RSS 全文输出</strong>
            <small>关闭则 RSS 仅输出 description 摘要</small>
          </span>
          <input v-model="settings.rssFullContent" type="checkbox" class="toggle" :disabled="!settings.rssEnabled" />
        </label>

        <label class="field">
          <span class="field-label">站点公开 URL</span>
          <input
            v-model="settings.siteUrl"
            type="url"
            placeholder="https://your-domain.com"
            maxlength="255"
          />
          <small class="field-hint">用于 sitemap / rss / canonical / og:url 拼接</small>
        </label>

        <label class="field">
          <span class="field-label">Google Search Console 验证</span>
          <input
            v-model="settings.googleSiteVerification"
            type="text"
            placeholder="googleXXXXXXXXXX 或 meta 内容"
            maxlength="255"
          />
          <small class="field-hint">填了之后会写入 &lt;meta name="google-site-verification"&gt;</small>
        </label>

        <label class="field">
          <span class="field-label">Bing Webmaster 验证</span>
          <input
            v-model="settings.bingSiteVerification"
            type="text"
            placeholder="msvalidate.01"
            maxlength="255"
          />
        </label>

        <div class="field">
          <span class="field-label">IndexNow 密钥</span>
          <div class="input-row">
            <input
              v-model="settings.indexNowKey"
              type="text"
              placeholder="留空则不推送"
              maxlength="128"
              spellcheck="false"
              autocomplete="off"
            />
            <button class="btn-ghost sm" type="button" @click="generateIndexNowKey">生成</button>
          </div>
          <small class="field-hint">8-128 位字母、数字或 -。保存后文章发布、修改、下线时自动通知 Bing、Yandex 等搜索引擎</small>
        </div>
      </div>

      <footer class="block-foot">
        <button class="btn-primary" type="button" :disabled="submitting" @click="save">
          <Icon name="check" :size="13" />
          {{ submitting ? '保存中…' : '保存设置' }}
        </button>
      </footer>
    </section>

    <!-- ============ IndexNow ============ -->
    <section v-if="settings" class="card-block">
      <header class="block-head in-head">
        <h2 class="h-section">IndexNow <span class="dim">主动通知 Bing、Yandex、Naver 等搜索引擎</span></h2>
        <button class="btn-ghost sm" type="button" :disabled="!!indexNowBusy" @click="indexNowAction('refresh')">
          <Icon name="reset" :size="12" /> 刷新
        </button>
      </header>

      <p v-if="!indexNow" class="in-note">无法读取 IndexNow 状态。</p>
      <template v-else>
        <p v-if="keyUnsaved" class="in-note warn">密钥已修改但还没保存，点上方「保存设置」后生效。</p>
        <p v-else-if="!indexNow.configured" class="in-note">还没有设置密钥：在上方「IndexNow 密钥」点「生成」并保存即可启用。</p>
        <p v-else-if="!indexNow.seoEnabled" class="in-note warn">SEO 总开关已关闭，不会推送。</p>

        <template v-if="indexNow.configured && !keyUnsaved">
          <div class="in-key">
            <span class="in-key-label">密钥文件</span>
            <a :href="indexNow.keyLocation ?? '#'" target="_blank" rel="noopener" class="in-key-url">{{ indexNow.keyLocation }}</a>
            <span v-if="indexNow.keyCheck" class="in-check" :data-ok="indexNow.keyCheck.ok">
              {{ indexNow.keyCheck.ok ? '✓' : '✗' }} {{ indexNow.keyCheck.message }}
            </span>
            <button class="btn-ghost sm" type="button" :disabled="!!indexNowBusy" @click="indexNowAction('verify')">
              {{ indexNowBusy === 'verify' ? '检查中…' : '检查可访问' }}
            </button>
          </div>

          <div class="in-actions">
            <div class="in-submit-all">
              <button class="btn-primary" type="button" :disabled="!!indexNowBusy || !indexNow.seoEnabled" @click="indexNowAction('all')">
                {{ indexNowBusy === 'all' ? '提交中…' : '推送全站' }}
              </button>
              <small class="field-hint">推送所有允许收录的页面。首次启用或改版后用一次即可，平时发布文章会自动推送</small>
            </div>
            <label class="field in-paths">
              <span class="field-label">推送指定地址</span>
              <textarea
                v-model="indexNowPaths"
                rows="2"
                :placeholder="`每行一个，站内路径或本站完整网址，例如\n/post/hello-world`"
                spellcheck="false"
              />
              <span class="in-paths-foot">
                <button class="btn-ghost sm" type="button" :disabled="!!indexNowBusy || !indexNow.seoEnabled" @click="indexNowAction('paths')">
                  {{ indexNowBusy === 'paths' ? '提交中…' : '推送' }}
                </button>
              </span>
            </label>
          </div>
        </template>

        <p v-if="indexNowMsg" class="in-msg" :data-kind="indexNowMsg.kind">{{ indexNowMsg.text }}</p>

        <div v-if="indexNow.configured" class="in-recent">
          <h3 class="in-recent-title">最近推送 <span class="dim">（后端重启后清空）</span></h3>
          <p v-if="!indexNow.recent.length" class="in-note">还没有推送记录。</p>
          <div v-else class="table-wrap">
            <table class="in-table">
              <thead>
                <tr><th>时间</th><th>来源</th><th>地址</th><th>结果</th></tr>
              </thead>
              <tbody>
                <tr v-for="(a, i) in indexNow.recent" :key="`${a.at}-${i}`">
                  <td class="nowrap">{{ fmtTime(a.at) }}</td>
                  <td class="nowrap">{{ TRIGGER_LABEL[a.trigger] ?? a.trigger }}</td>
                  <td :title="a.urls.join('\n')">
                    <span class="in-url">{{ a.urls[0] }}</span>
                    <span v-if="a.urlCount > 1" class="dim"> 等 {{ a.urlCount }} 个</span>
                  </td>
                  <td class="in-result" :data-ok="a.success">
                    <span class="nowrap">{{ a.success ? '✓' : '✗' }} {{ a.status || '—' }}</span>
                    <span class="dim">{{ a.result }}</span>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>
      </template>
    </section>

    <!-- ============ 诊断（按 category 分块） ============ -->
    <div class="diag-grid">
      <section v-for="g in grouped" v-show="g.items.length" :key="g.key" class="card-block diag-group">
        <header class="diag-head">
          <h2 class="h-section"><span class="cat-dot" :data-cat="g.key" />{{ g.label }}</h2>
          <span class="diag-counts">
            <span v-if="countBy(g.items, 'fail')" class="c-fail">{{ countBy(g.items, 'fail') }} 错误</span>
            <span v-if="countBy(g.items, 'warn')" class="c-warn">{{ countBy(g.items, 'warn') }} 警告</span>
            <span class="c-ok">{{ countBy(g.items, 'ok') }}/{{ g.items.length }} 通过</span>
          </span>
        </header>

        <ul class="diag">
          <li v-for="it in problems(g.items)" :key="it.key" :data-status="it.status">
            <span class="diag-icon" :aria-label="it.status">{{ icon(it.status) }}</span>
            <span class="diag-title">{{ it.title }}</span>
            <span class="diag-detail" :title="it.detail ?? ''">{{ it.detail }}</span>
            <span class="diag-sev" :data-severity="it.severity">{{ SEVERITY_LABEL[it.severity] ?? it.severity }}</span>
          </li>

          <template v-if="passed(g.items).length">
            <li v-if="!expanded[g.key]" class="diag-more">
              <button type="button" @click="expanded[g.key] = true">✓ {{ passed(g.items).length }} 项已通过，展开</button>
            </li>
            <template v-else>
              <li v-for="it in passed(g.items)" :key="it.key" data-status="ok">
                <span class="diag-icon" aria-label="ok">{{ icon('ok') }}</span>
                <span class="diag-title">{{ it.title }}</span>
                <span class="diag-detail" :title="it.detail ?? ''">{{ it.detail }}</span>
                <span class="diag-sev" :data-severity="it.severity">{{ SEVERITY_LABEL[it.severity] ?? it.severity }}</span>
              </li>
              <li class="diag-more"><button type="button" @click="expanded[g.key] = false">收起已通过</button></li>
            </template>
          </template>
        </ul>
      </section>
    </div>

    <!-- ============ 索引指南（静态文案，给运营式参考） ============ -->
    <section class="card-block guide">
      <header class="block-head">
        <h2 class="h-section">提交索引</h2>
      </header>
      <ol class="steps">
        <li>
          打开
          <a href="https://search.google.com/search-console" target="_blank" rel="noopener">Google Search Console</a>
          → 添加资源 → "网址前缀" 输入站点 URL → 选 "HTML 标记" 验证。
        </li>
        <li>
          把验证字符串粘到上面的 "Google 验证" 字段，保存后访问首页查看
          <code>&lt;meta name="google-site-verification"&gt;</code> 是否生效。
        </li>
        <li>
          在 GSC 提交 <code>https://your-domain.com/sitemap.xml</code>。
          通常 1-7 天看到收录情况。
        </li>
        <li>
          可选：在 <a href="https://www.bing.com/webmasters" target="_blank" rel="noopener">Bing Webmaster</a>
          一键导入 GSC 资源。
        </li>
        <li>
          可选 IndexNow：在上方设置密钥并保存，点「推送全站」一次；之后发布文章会自动推送，
          Bing / Yandex 通常几分钟内就能发现新页面（Google 不支持 IndexNow，仍以 sitemap 为准）。
        </li>
      </ol>
    </section>

    <!-- ============ 直链 ============ -->
    <section class="card-block links">
      <header class="block-head">
        <h2 class="h-section">直链</h2>
      </header>
      <ul class="quick-links">
        <li>
          <a :href="`${siteBase}/sitemap.xml`" target="_blank" rel="noopener">/sitemap.xml</a>
          <span class="dim">— sitemap，提交给搜索引擎</span>
        </li>
        <li>
          <a :href="`${siteBase}/rss.xml`" target="_blank" rel="noopener">/rss.xml</a>
          <span class="dim">— RSS feed，订阅器读取</span>
        </li>
        <li>
          <a :href="`${siteBase}/robots.txt`" target="_blank" rel="noopener">/robots.txt</a>
          <span class="dim">— 爬虫协议（后端按站点设置生成）</span>
        </li>
      </ul>
    </section>
  </template>
</template>

<style scoped>
.muted { font-family: var(--font-display); font-size: 0.85rem; color: var(--text-muted); }

/* ============ Hero 健康分 ============ */
.hero {
  display: grid;
  grid-template-columns: minmax(220px, 320px) 1fr;
  gap: 1rem;
  margin-bottom: 1rem;
}
@media (max-width: 700px) { .hero { grid-template-columns: 1fr; } }

.score-card {
  display: flex; align-items: center; gap: 1rem;
  padding: 1.2rem 1.4rem;
  background: var(--bg-elev);
  border: 1px solid var(--border);
  border-radius: var(--radius);
  font-family: var(--font-display);
}
.score {
  font-size: 3.2rem; font-weight: 800; line-height: 1;
  letter-spacing: -0.04em;
  font-variant-numeric: tabular-nums;
  min-width: 92px;
}
.score-meta { display: flex; flex-direction: column; gap: 0.2rem; }
.score-label { font-size: 0.74rem; letter-spacing: 0.06em; text-transform: uppercase; color: var(--text-soft); }
.score-level { font-size: 1rem; font-weight: 700; }
.score-total { font-size: 0.78rem; color: var(--text-muted); }

.counts {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 0.6rem;
}
.count-cell {
  display: flex; flex-direction: column; align-items: center; justify-content: center;
  gap: 0.15rem;
  padding: 1rem 0.6rem;
  background: var(--bg-elev);
  border: 1px solid var(--border);
  border-radius: var(--radius);
  font-family: var(--font-display);
}
.count-cell.ok   { background: var(--accent-soft); border-color: var(--accent); }
.count-cell.warn { background: var(--warn-soft);   border-color: var(--warn); }
.count-cell.fail { background: var(--danger-soft); border-color: var(--danger); }
.count-num {
  font-size: 1.7rem; font-weight: 800; line-height: 1;
  font-variant-numeric: tabular-nums;
}
.count-cell.ok .count-num   { color: var(--accent); }
.count-cell.warn .count-num { color: var(--warn); }
.count-cell.fail .count-num { color: var(--danger); }
.count-cell.info .count-num { color: var(--text-muted); }
.count-label { font-size: 0.74rem; color: var(--text-soft); letter-spacing: 0.06em; }

/* ============ Block ============ */
.card-block {
  padding: 1.1rem 1.3rem;
  background: var(--bg-elev);
  border: 1px solid var(--border);
  border-radius: var(--radius);
  margin: 0 0 1rem;
  font-family: var(--font-display);
}
.block-head {
  display: flex; align-items: center; justify-content: space-between;
  gap: 0.4rem; margin-bottom: 0.85rem;
}
.h-section {
  display: inline-flex; align-items: center; gap: 0.45rem;
  margin: 0; font-size: 0.95rem; font-weight: 800;
}
.h-section .dim { color: var(--text-soft); font-weight: 500; font-size: 0.78rem; }
.block-foot { display: flex; justify-content: flex-end; margin-top: 0.85rem; }

.cat-dot {
  width: 9px; height: 9px; border-radius: 50%;
  background: var(--accent);
}
.cat-dot[data-cat='content']      { background: var(--info); }
.cat-dot[data-cat='indexing']     { background: var(--warn); }
.cat-dot[data-cat='verification'] { background: var(--text-muted); }

.flash {
  font-size: 0.78rem;
  color: var(--accent);
  background: var(--accent-soft);
  padding: 0.15rem 0.55rem;
  border-radius: 999px;
  border: 1px solid var(--accent);
}

/* ============ 设置表单 ============ */
.settings-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 0.85rem;
}
@media (max-width: 720px) { .settings-grid { grid-template-columns: 1fr; } }

.field {
  display: flex; flex-direction: column; gap: 0.3rem;
  padding: 0.7rem 0.85rem;
  background: var(--bg-soft);
  border: 1px solid var(--border);
  border-radius: 8px;
}
.field-label { font-size: 0.78rem; font-weight: 600; color: var(--text); }
.field-hint { font-size: 0.72rem; color: var(--text-soft); }
.btn-ghost { white-space: nowrap; }

/* ============ IndexNow ============ */
.in-head { align-items: flex-start; }
.in-head .h-section { flex-wrap: wrap; row-gap: 0.15rem; }
.input-row { display: flex; gap: 0.5rem; align-items: center; }
.input-row input { flex: 1; min-width: 0; font-family: var(--font-code); }
.in-note { margin: 0 0 0.75rem; font-size: 0.82rem; color: var(--text-muted); }
.in-note.warn { color: var(--warn); }
.in-key {
  display: flex; flex-wrap: wrap; align-items: center; gap: 0.5rem 0.75rem;
  padding: 0.6rem 0.85rem; margin-bottom: 0.85rem;
  background: var(--bg-soft); border: 1px solid var(--border); border-radius: 8px;
  font-size: 0.8rem;
}
.in-key-label { font-weight: 600; color: var(--text); }
.in-key-url { font-family: var(--font-code); color: var(--accent); word-break: break-all; }
.in-check { color: var(--danger); }
.in-check[data-ok='true'] { color: var(--accent); }
.in-key .btn-ghost { margin-left: auto; }
.in-actions { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1.3fr); gap: 0.85rem; align-items: start; }
@media (max-width: 720px) { .in-actions { grid-template-columns: 1fr; } }
.in-submit-all { display: flex; flex-direction: column; align-items: flex-start; gap: 0.45rem; padding: 0.7rem 0.1rem; }
.in-paths textarea {
  resize: vertical; min-height: 3.2rem;
  padding: 0.45rem 0.7rem;
  background: var(--bg-elev-strong); border: 1px solid var(--border); border-radius: 6px;
  color: var(--text); font-family: var(--font-code); font-size: 0.8rem; line-height: 1.5;
}
.in-paths textarea:focus { outline: none; border-color: var(--accent); }
.in-paths-foot { display: flex; justify-content: flex-end; }
.in-msg { margin: 0.75rem 0 0; font-size: 0.8rem; color: var(--accent); }
.in-msg[data-kind='err'] { color: var(--danger); }
.in-recent { margin-top: 1rem; }
.in-recent-title { margin: 0 0 0.5rem; font-size: 0.85rem; font-weight: 700; }
.in-recent-title .dim, .in-table .dim { color: var(--text-soft); font-weight: 400; }
.table-wrap { overflow-x: auto; }
.in-table { width: 100%; border-collapse: collapse; font-size: 0.78rem; }
.in-table th {
  text-align: left; font-weight: 600; color: var(--text-soft);
  padding: 0.35rem 0.5rem; border-bottom: 1px solid var(--border);
}
.in-table td { padding: 0.4rem 0.5rem; border-bottom: 1px solid var(--border); vertical-align: top; }
.in-table tr:last-child td { border-bottom: 0; }
.in-url { font-family: var(--font-code); word-break: break-all; }
.in-result { color: var(--danger); }
.in-result[data-ok='true'] { color: var(--accent); }
.in-result .dim { display: block; margin-top: 0.1rem; }
.nowrap { white-space: nowrap; }

/* ============ 诊断列表（紧凑：一项一行，问题在前） ============ */
.diag-grid {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 0.75rem;
  margin-bottom: 1rem;
}
.diag-group { margin: 0; }
.diag-head { display: flex; align-items: center; justify-content: space-between; gap: 0.75rem; margin-bottom: 0.4rem; }
.diag-head .h-section { display: inline-flex; align-items: center; gap: 0.45rem; margin: 0; }
.diag-counts { display: inline-flex; gap: 0.6rem; font-size: 0.72rem; white-space: nowrap; }
.c-fail { color: var(--danger); font-weight: 600; }
.c-warn { color: var(--warn); font-weight: 600; }
.c-ok { color: var(--text-soft); }

.diag { list-style: none; margin: 0; padding: 0; }
.diag li {
  display: grid;
  grid-template-columns: 16px auto minmax(0, 1fr) auto;
  align-items: center;
  gap: 0.55rem;
  min-height: 34px;
  padding: 0.3rem 0.1rem;
  border-top: 1px solid var(--border);
  font-size: 0.82rem;
}
.diag li:first-child { border-top: 0; }
.diag-icon {
  width: 16px; height: 16px;
  display: inline-flex; align-items: center; justify-content: center;
  border-radius: 50%; font-size: 0.66rem; font-weight: 800; line-height: 1;
}
li[data-status='ok'] .diag-icon   { color: var(--text-soft); border: 1px solid var(--border-strong); }
li[data-status='warn'] .diag-icon { background: var(--warn);   color: var(--bg); }
li[data-status='fail'] .diag-icon { background: var(--danger); color: var(--bg); }
li[data-status='info'] .diag-icon { color: var(--info); border: 1px solid var(--info); }
.diag-title { color: var(--text); font-weight: 600; white-space: nowrap; }
li[data-status='ok'] .diag-title { color: var(--text-muted); font-weight: 500; }
.diag-detail { overflow: hidden; color: var(--text-soft); white-space: nowrap; text-overflow: ellipsis; }
.diag-sev { color: var(--text-soft); font-size: 0.68rem; }
.diag-sev[data-severity='high'] { color: var(--danger); font-weight: 600; }
.diag-sev[data-severity='medium'] { color: var(--warn); }
.diag-more { grid-template-columns: 1fr !important; }
.diag-more button {
  justify-self: start;
  padding: 0.15rem 0;
  border: 0;
  background: transparent;
  color: var(--text-soft);
  font-family: var(--font-display);
  font-size: 0.76rem;
  cursor: pointer;
}
.diag-more button:hover { color: var(--accent); }

@media (max-width: 640px) {
  .diag-grid { grid-template-columns: minmax(0, 1fr); }
  .diag li { grid-template-columns: 16px minmax(0, 1fr) auto; }
  .diag-detail { grid-column: 2 / 4; white-space: normal; }
}

/* ============ 索引指南 ============ */
.guide .steps {
  margin: 0; padding-left: 1.2rem;
  display: flex; flex-direction: column; gap: 0.5rem;
  font-size: 0.86rem; line-height: 1.7; color: var(--text-muted);
}
.guide .steps li::marker { color: var(--accent); font-weight: 700; }
.guide a { color: var(--accent); text-decoration: underline; text-decoration-color: var(--accent-soft); }
.guide code { font-family: var(--font-code); font-size: 0.78rem; padding: 0.05em 0.35em; background: var(--code-bg); border: 1px solid var(--border); border-radius: 3px; color: var(--accent); }

/* ============ 直链 ============ */
.quick-links {
  list-style: none; margin: 0; padding: 0;
  display: flex; flex-direction: column; gap: 0.4rem;
}
.quick-links li {
  display: flex; align-items: baseline; gap: 0.5rem;
  font-size: 0.86rem; color: var(--text-muted);
}
.quick-links a {
  font-family: var(--font-code);
  color: var(--accent);
  text-decoration: underline;
  text-decoration-color: var(--accent-soft);
}
.dim { color: var(--text-soft); }
</style>
