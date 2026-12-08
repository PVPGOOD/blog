<script setup lang="ts">
import { useAdminAnalytics } from './AdminAnalyticsView'

const {
  days,
  overview, timeline, topPosts, sources, referrers, bots,
  loading, error,
  maxViews, maxVisitors,
  srcLabel, srcColor, deviceLabel,
} = useAdminAnalytics()
</script>

<template>
  <header class="head">
    <div class="head-row">
      <h1 class="title">流量分析</h1>
      <div class="range">
        <label>窗口</label>
        <select v-model.number="days">
          <option :value="7">最近 7 天</option>
          <option :value="14">最近 14 天</option>
          <option :value="30">最近 30 天</option>
          <option :value="60">最近 60 天</option>
          <option :value="90">最近 90 天</option>
        </select>
      </div>
    </div>
    <p class="muted">仅你自己看，前端路由切换时上报，已自动剔除爬虫与 admin 后台。</p>
  </header>

  <p v-if="loading" class="muted">加载中…</p>
  <p v-else-if="error" class="err">{{ error }}</p>

  <template v-else>
    <!-- ============ 概览 ============ -->
    <section v-if="overview" class="grid five">
      <div class="card">
        <span class="lbl">独立浏览</span>
        <span class="num">{{ overview.uniqueViews }}</span>
        <span class="sub">30 分钟去重 · 真实进入次数</span>
      </div>
      <div class="card subtle">
        <span class="lbl">总浏览（含重复）</span>
        <span class="num">{{ overview.totalViews }}</span>
        <span class="sub">含 F5 / 重新打开 / 多 tab</span>
      </div>
      <div class="card">
        <span class="lbl">独立访客</span>
        <span class="num">{{ overview.uniqueVisitors }}</span>
        <span class="sub">按浏览器 session 估算</span>
      </div>
      <div class="card subtle">
        <span class="lbl">机器流量</span>
        <span class="num">{{ overview.botViews }}</span>
        <span class="sub">已从其它指标剔除</span>
      </div>
      <div class="card">
        <span class="lbl">设备分布</span>
        <div class="chips">
          <span v-for="d in overview.devices" :key="d.device" class="chip">
            {{ deviceLabel(d.device) }} <b>{{ d.count }}</b>
          </span>
        </div>
      </div>
    </section>

    <!-- ============ 趋势图 ============ -->
    <section class="card-block">
      <h2 class="h-section">访问趋势</h2>
      <div class="chart">
        <div
          v-for="p in timeline"
          :key="p.date"
          class="bar-col"
          :title="`${p.date} · 浏览 ${p.views} · 访客 ${p.visitors}`"
        >
          <div class="bar views" :style="{ height: (p.views / maxViews) * 100 + '%' }" />
          <div class="bar visitors" :style="{ height: (p.visitors / maxVisitors) * 60 + '%' }" />
        </div>
      </div>
      <div class="legend">
        <span class="legend-item"><span class="sw views" /> 浏览量</span>
        <span class="legend-item"><span class="sw visitors" /> 独立访客</span>
      </div>
    </section>

    <!-- ============ 来源 + 来源详情 ============ -->
    <section class="grid two">
      <div class="card-block">
        <h2 class="h-section">来源类型</h2>
        <ul class="bar-list">
          <li v-for="s in overview?.sources" :key="s.type">
            <div class="row-line">
              <span class="dot" :style="{ background: srcColor(s.type) }" />
              <span class="row-label">{{ srcLabel(s.type) }}</span>
              <span class="row-num">{{ s.count }}</span>
            </div>
            <div class="row-bar">
              <div class="row-bar-fill"
                :style="{
                  width: (s.count / (overview?.totalViews || 1)) * 100 + '%',
                  background: srcColor(s.type)
                }" />
            </div>
          </li>
        </ul>
      </div>

      <div class="card-block">
        <h2 class="h-section">来源详情（搜索引擎 / 社交 / 外链）</h2>
        <ul class="src-list">
          <li v-for="(s, i) in sources" :key="i">
            <span class="src-name">
              {{ s.sourceName ?? srcLabel(s.sourceType) }}
              <span class="src-type" :data-type="s.sourceType">{{ srcLabel(s.sourceType) }}</span>
            </span>
            <span class="src-count">{{ s.count }}</span>
          </li>
        </ul>
      </div>
    </section>

    <!-- ============ Top Posts ============ -->
    <section class="card-block">
      <h2 class="h-section">最受欢迎的文章</h2>
      <table v-if="topPosts.length" class="tbl">
        <thead>
          <tr>
            <th class="th-rank">#</th>
            <th>标题</th>
            <th class="num">独立浏览</th>
            <th class="num">重复</th>
            <th class="num">访客</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="(p, i) in topPosts" :key="p.slug">
            <td class="rank">{{ i + 1 }}</td>
            <td>
              <a :href="`/post/${encodeURIComponent(p.slug)}`" target="_blank" class="t-link">
                {{ p.title }}
              </a>
              <span v-if="p.status !== 'published'" class="badge" :data-status="p.status">{{ p.status }}</span>
            </td>
            <td class="num">{{ p.views }}</td>
            <td class="num dim">{{ p.repeats }}</td>
            <td class="num">{{ p.visitors }}</td>
          </tr>
        </tbody>
      </table>
      <p v-else class="muted">暂无数据。等真实访客或自己点几下文章详情页就会出现。</p>
    </section>

    <!-- ============ Referrers + Bots ============ -->
    <section class="grid two">
      <div class="card-block">
        <h2 class="h-section">外部 Referrer (Top {{ referrers.length }})</h2>
        <ul class="ref-list" v-if="referrers.length">
          <li v-for="r in referrers" :key="r.referrer">
            <a :href="r.referrer" target="_blank" rel="noopener noreferrer" class="ref-url">{{ r.referrer }}</a>
            <span class="ref-count">{{ r.count }}</span>
          </li>
        </ul>
        <p v-else class="muted">暂无外部 referer。</p>
      </div>

      <div class="card-block">
        <h2 class="h-section">页面上报中的机器流量</h2>
        <p class="muted small">执行了前端脚本的自动化访问（无头浏览器、预览服务等）。搜索引擎爬虫的抓取情况见「概览 → 爬虫抓取」。</p>
        <ul class="ref-list" v-if="bots.length">
          <li v-for="b in bots" :key="b.ua">
            <span class="ref-url" :title="b.ua">{{ b.ua }}</span>
            <span class="ref-count">{{ b.count }}</span>
          </li>
        </ul>
        <p v-else class="muted">暂无。</p>
      </div>
    </section>
  </template>
</template>

<style scoped src="./AdminAnalyticsView.css"></style>
