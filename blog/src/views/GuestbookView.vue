<script setup lang="ts">
import CommentForm from '@/components/comment/CommentForm.vue'
import { Icon } from '@blog/common/components'
import { safeUrl } from '@blog/common'
import { useGuestbookView } from './GuestbookView'
import { blockHtml, pageText } from '@/site/profile'

const {
  totalCount, loading, error, submitting, submitError,
  sortedEntries, currentUser,
  guidelinesOpen,
  profile, vote, isOwnEntry,
  authorSeed, avatarHue, avatarLetter, relativeTime,
  onSubmit, onRemove,
} = useGuestbookView()
</script>

<template>
  <div class="guestbook-page">
    <section class="head fade-up">
      <span class="page-label">GUESTBOOK</span>
      <h1 class="title">{{ pageText('guestbook').title }}</h1>
      <p v-if="pageText('guestbook').intro" class="muted">{{ pageText('guestbook').intro }}</p>
    </section>

    <section class="board" aria-label="留言板">
    <!-- 顶部统计 + 准则 -->
    <header class="top-bar">
      <div class="stat">
        <span class="stat-num">{{ totalCount }}</span>
        <span class="stat-label">条留言</span>
      </div>
      <button class="guide-btn" type="button" @click="guidelinesOpen = !guidelinesOpen">
        <Icon name="info" :size="13" />
        <span>留言说明</span>
      </button>
    </header>

    <Transition name="fade">
      <aside v-if="guidelinesOpen" class="guidelines glass">
        <h3>留言说明 & 隐私</h3>
        <div class="rich-text" v-html="blockHtml('guestbook-guidelines')" />
        <button class="guide-close" type="button" @click="guidelinesOpen = false">知道了</button>
      </aside>
    </Transition>

    <p v-if="error" class="board-err">{{ error }}</p>
    <p v-if="submitError" class="board-err">{{ submitError }}</p>

    <!-- 留言流 -->
    <div v-if="sortedEntries.length" class="entries">
      <article
        v-for="e in sortedEntries"
        :key="e.id"
        class="entry"
      >
        <div
          class="avatar"
          :style="{ background: `hsl(${avatarHue(authorSeed(e))} 65% 52%)` }"
        >
          {{ avatarLetter(e.author) }}
        </div>

        <div class="body">
          <div class="meta">
            <span class="author">{{ e.author }}</span>
            <span v-if="e.isAuthor" class="author-badge">站长</span>
            <span v-if="e.isPending" class="author-badge pending-badge" title="内容审核通过后才会公开显示">待审核</span>
            <span class="dot">·</span>
            <span class="time">{{ relativeTime(e.createdAt) }}</span>
            <a
              v-if="e.website"
              class="website"
              :href="safeUrl(e.website)"
              target="_blank"
              rel="nofollow ugc noopener noreferrer"
            >
              <Icon name="link" :size="11" />
              <span>{{ e.website.replace(/^https?:\/\//, '').replace(/\/$/, '') }}</span>
            </a>
          </div>

          <div class="content" v-html="e.contentHtml"></div>

          <div class="actions">
            <button
              class="vote-btn"
              :class="{ active: e.myVote === 'like' }"
              type="button"
              :aria-pressed="e.myVote === 'like'"
              @click="vote(e.id)"
            >
              <Icon name="thumb-up" :size="14" />
              <span v-if="(e.likes ?? 0) > 0" class="vote-count">{{ e.likes }}</span>
            </button>
            <button
              v-if="isOwnEntry(e)"
              class="action-btn danger"
              type="button"
              @click="onRemove(e.id)"
            >
              <Icon name="trash" :size="13" />
              <span>删除</span>
            </button>
          </div>
        </div>
      </article>
    </div>

    <div v-else-if="loading" class="empty">
      <span>加载留言中…</span>
    </div>
    <div v-else class="empty">
      <span>留言板空空如也。</span>
      <span class="empty-sub">来留下第一条吧 ✏️</span>
    </div>

    <!-- 发表表单 -->
    <div class="composer">
      <h2 class="composer-title">写下留言</h2>
      <CommentForm
        submit-label="发布留言"
        placeholder="说点什么吧… 支持完整 Markdown"
        :initial-author="profile.author"
        :initial-email="profile.email"
        :initial-website="profile.website"
        :current-user="currentUser"
        :submitting="submitting"
        @submit="onSubmit"
      />
    </div>
    </section>
  </div>
</template>

<style scoped src="./GuestbookView.css"></style>
