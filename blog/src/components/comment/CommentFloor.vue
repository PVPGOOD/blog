<script setup lang="ts">
import CommentForm from './CommentForm.vue'
import { Icon } from '@blog/common/components'
import { safeUrl } from '@blog/common'
import {
  useCommentFloor,
  relativeTime,
  type CommentFloorProps,
  type FloorEmit,
  type ReplyPayload,
} from './CommentFloor'

const props = defineProps<CommentFloorProps>()

const emit = defineEmits<{
  reply: [floorId: number, payload: ReplyPayload]
  remove: [floorId: number]
  removeReply: [floorId: number, replyId: string]
}>()

function dispatch(e: FloorEmit) {
  if (e.type === 'reply') emit('reply', e.floorId, e.payload)
  else if (e.type === 'remove') emit('remove', e.floorId)
  else emit('removeReply', e.floorId, e.replyId)
}

const {
  onFloorVote, onReplyVote,
  fmtCount,
  replyTarget, repliesOpen, openReply, closeReply,
  findReplyAuthor, findReplySnippet,
  isTombstone,
  tip, tipEl,
  showTip, hideTip, keepTip,
  jumpToReply,
  prefillForReply, onSubmit,
  avatarStyle, avatarLetter,
  repliesByOrder,
  canDeleteFloor, isFloorTombstone,
  deleteFloor, deleteReply,
} = useCommentFloor(props, dispatch)
</script>

<template>
  <!-- 整楼 = 一张深色卡片，楼主 + 楼中楼都在内部 -->
  <article
    class="floor-card"
    :id="`cmt-floor-${floor.serverId}`"
    :class="{ 'is-tombstone-card': isFloorTombstone }"
  >
    <!-- 楼主 -->
    <div class="thread-root">
      <template v-if="isFloorTombstone">
        <div class="tombstone tombstone-floor">
          <Icon name="trash" :size="13" />
          <span>此楼层已被删除</span>
        </div>
      </template>
      <template v-else>
        <div class="row-top">
          <span class="avatar" :style="avatarStyle(floor.author + floor.serverId)">
            {{ avatarLetter(floor.author) }}
          </span>
          <div class="head-meta">
            <span class="author">{{ floor.author }}</span>
            <span v-if="floor.isAuthor" class="role-pill">作者</span>
            <span v-if="floor.isPending" class="role-pill pending-pill" title="内容审核通过后才会公开显示">待审核</span>
            <span v-else-if="floor.id === 1" class="role-pill subtle">沙发</span>
            <span v-else-if="floor.id === 2" class="role-pill subtle">板凳</span>
            <span v-else-if="floor.id === 3" class="role-pill subtle">地板</span>
            <span class="time">{{ relativeTime(floor.createdAt) }}</span>
            <a
              v-if="floor.website"
              :href="safeUrl(floor.website)"
              target="_blank"
              rel="nofollow ugc noopener noreferrer"
              class="website"
            >{{ floor.website.replace(/^https?:\/\//, '').replace(/\/$/, '') }}</a>
          </div>
          <button
            v-if="canDeleteFloor"
            class="head-act"
            title="删除此楼"
            @click="deleteFloor"
          >
            <Icon name="trash" :size="13" />
          </button>
        </div>

        <!-- 内容（与头像左对齐：左侧留出头像宽度） -->
        <div class="indent-1">
          <div class="content" v-html="floor.contentHtml" />

          <!-- 行动栏：投票 / 表情占位 / 右侧回复数 -->
          <div class="bar">
            <button
              class="vote-pill"
              :class="{ active: floor.myVote === 'like' }"
              aria-label="赞同"
              @click="onFloorVote('like')"
            >
              <Icon name="thumb-up" :size="13" />
              <span class="num">{{ fmtCount(floor.likes) || 0 }}</span>
            </button>
            <button
              class="icon-pill"
              :class="{ active: floor.myVote === 'dislike' }"
              aria-label="不赞同"
              @click="onFloorVote('dislike')"
            >
              <Icon name="thumb-down" :size="13" />
              <span v-if="(floor.dislikes ?? 0) > 0" class="num">{{ fmtCount(floor.dislikes) }}</span>
            </button>
            <button
              class="icon-pill"
              :class="{ active: replyTarget === 'floor' }"
              aria-label="回复"
              @click="openReply('floor')"
            >
              <Icon name="message" :size="13" />
            </button>

            <span class="bar-spacer" />

            <button
              v-if="floor.replies.length"
              class="reply-count"
              type="button"
              @click="repliesOpen = !repliesOpen"
            >
              <Icon
                name="arrow-right"
                :size="11"
                :class="['caret', { open: repliesOpen }]"
              />
              {{ floor.replies.length }} 条回复
            </button>
          </div>

          <!-- 回复楼主表单 -->
          <Transition name="slide">
            <div v-if="replyTarget === 'floor'" class="reply-form-wrap">
              <CommentForm
                variant="reply"
                :placeholder="`回复 ${floor.author}`"
                submit-label="回复"
                show-cancel
                autofocus
                :prefill="prefillForReply"
                :initial-author="defaultAuthor"
                :initial-email="defaultEmail"
                :initial-website="defaultWebsite"
                :current-user="currentUser"
                :submitting="submitting"
                @submit="onSubmit"
                @cancel="closeReply"
              />
            </div>
          </Transition>
        </div>
      </template>
    </div>

    <!-- 楼中楼：直接在卡片内继续，缩进与楼主内容对齐 -->
    <Transition name="fade">
      <div v-if="floor.replies.length && repliesOpen" class="replies-block">
        <article
          v-for="r in repliesByOrder()"
          :key="r.id"
          :id="`cmt-${r.id}`"
          class="reply"
          :class="{ 'is-nested': !!r.parentId, 'is-tombstone': isTombstone(r) }"
        >
          <template v-if="isTombstone(r)">
            <div class="tombstone">
              <Icon name="trash" :size="11" />
              <span>此评论已被删除</span>
            </div>
          </template>
          <template v-else>
            <div class="row-top">
              <span class="avatar small" :style="avatarStyle(r.author + r.id)">
                {{ avatarLetter(r.author) }}
              </span>
              <div class="head-meta">
                <span class="author">{{ r.author }}</span>
                <span v-if="r.isAuthor" class="role-pill">作者</span>
                <span v-if="r.isPending" class="role-pill pending-pill" title="内容审核通过后才会公开显示">待审核</span>
                <span class="time">{{ relativeTime(r.createdAt) }}</span>
              </div>
              <button
                v-if="r.canDelete"
                class="head-act"
                title="删除此回复"
                @click="deleteReply(r)"
              >
                <Icon name="trash" :size="12" />
              </button>
            </div>

            <div class="indent-1">
              <!-- 引用气泡：回复别人时显示父级片段 -->
              <a
                v-if="r.parentId"
                class="quote-card"
                :title="`点击跳转到 ${findReplyAuthor(r.parentId)} 的回复`"
                :href="`#cmt-${r.parentId}`"
                @click="jumpToReply(r.parentId, $event)"
                @mouseenter="showTip(r.parentId, $event)"
                @mouseleave="hideTip"
                @focus="showTip(r.parentId, $event as unknown as MouseEvent)"
                @blur="hideTip"
              >
                <Icon name="arrow-right" :size="11" class="quote-icon" />
                <span class="quote-prefix">回复</span>
                <span class="quote-author">@{{ findReplyAuthor(r.parentId) }}</span>
                <span class="quote-colon">：</span>
                <span class="quote-text">{{ findReplySnippet(r.parentId) }}</span>
              </a>

              <div class="content" v-html="r.contentHtml" />
              <div class="bar">
                <button
                  class="vote-pill"
                  :class="{ active: r.myVote === 'like' }"
                  aria-label="赞同"
                  @click="onReplyVote(r.id, 'like')"
                >
                  <Icon name="thumb-up" :size="12" />
                  <span class="num">{{ fmtCount(r.likes) || 0 }}</span>
                </button>
                <button
                  class="icon-pill"
                  :class="{ active: r.myVote === 'dislike' }"
                  aria-label="不赞同"
                  @click="onReplyVote(r.id, 'dislike')"
                >
                  <Icon name="thumb-down" :size="12" />
                  <span v-if="(r.dislikes ?? 0) > 0" class="num">{{ fmtCount(r.dislikes) }}</span>
                </button>
                <button
                  class="icon-pill"
                  :class="{ active: replyTarget === r.id }"
                  aria-label="回复"
                  @click="openReply(r.id)"
                >
                  <Icon name="message" :size="12" />
                </button>
              </div>

              <Transition name="slide">
                <div v-if="replyTarget === r.id" class="reply-form-wrap nested">
                  <CommentForm
                    variant="reply"
                    placeholder="回复评论"
                    submit-label="回复"
                    show-cancel
                    autofocus
                    :prefill="prefillForReply"
                    :initial-author="defaultAuthor"
                    :initial-email="defaultEmail"
                    :initial-website="defaultWebsite"
                    :current-user="currentUser"
                    :submitting="submitting"
                    @submit="onSubmit"
                    @cancel="closeReply"
                  />
                </div>
              </Transition>
            </div>
          </template>
        </article>
      </div>
    </Transition>

    <!-- 悬浮预览：hover 引用卡时浮出父级完整内容 -->
    <Teleport to="body">
      <Transition name="tip">
        <aside
          v-if="tip.visible"
          ref="tipEl"
          class="floating-tip"
          :style="{ left: tip.x + 'px', top: tip.y + 'px' }"
          role="tooltip"
          @mouseenter="keepTip"
          @mouseleave="hideTip"
        >
          <header class="tip-head">
            <span
              class="tip-avatar"
              :style="avatarStyle(tip.avatarSeed)"
            >{{ tip.avatarLetter }}</span>
            <div class="tip-head-meta">
              <span class="tip-author">{{ tip.author }}</span>
              <span v-if="tip.isAuthor" class="role-pill tip-role">作者</span>
            </div>
            <span class="tip-prefix">原文</span>
          </header>
          <div
            v-if="tip.tombstone"
            class="tip-body tombstoned"
          >此评论已被删除</div>
          <div
            v-else
            class="tip-body"
            v-html="tip.html"
          />
          <footer class="tip-foot">
            <Icon name="arrow-right" :size="11" />
            <span>点击跳转到这条评论</span>
          </footer>
        </aside>
      </Transition>
    </Teleport>
  </article>
</template>

<style scoped src="./CommentFloor.css"></style>
