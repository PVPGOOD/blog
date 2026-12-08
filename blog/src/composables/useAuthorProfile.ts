import { ref, watch, type Ref } from 'vue'

/**
 * 评论 / 留言表单作者信息预填。
 *
 * 不同 scope（comments / guestbook）用不同的 localStorage key，
 * 同一份逻辑共享：加载、写回、`remember()` 一次性更新。
 *
 * 站长登录后表单不需要这些信息，故 author / email / website 都可以为空字符串。
 */

export interface AuthorProfile {
  author: string
  email: string
  website: string
}

const KEYS = {
  comments: 'comment-author-profile-v1',
  guestbook: 'guestbook-author-profile-v1',
} as const

export type ProfileScope = keyof typeof KEYS

function emptyProfile(): AuthorProfile {
  return { author: '', email: '', website: '' }
}

function loadProfile(scope: ProfileScope): AuthorProfile {
  if (typeof localStorage === 'undefined') return emptyProfile()
  try {
    const raw = localStorage.getItem(KEYS[scope])
    if (raw) {
      const parsed = JSON.parse(raw)
      return {
        author: typeof parsed.author === 'string' ? parsed.author : '',
        email: typeof parsed.email === 'string' ? parsed.email : '',
        website: typeof parsed.website === 'string' ? parsed.website : '',
      }
    }
  } catch {}
  return emptyProfile()
}

function saveProfile(scope: ProfileScope, p: AuthorProfile) {
  if (typeof localStorage === 'undefined') return
  try {
    localStorage.setItem(KEYS[scope], JSON.stringify(p))
  } catch {}
}

export function useAuthorProfile(scope: ProfileScope): {
  profile: Ref<AuthorProfile>
  remember: (p: { author: string; email: string; website?: string }) => void
} {
  const profile = ref<AuthorProfile>(loadProfile(scope))

  watch(
    profile,
    (v) => saveProfile(scope, v),
    { deep: true }
  )

  function remember(p: { author: string; email: string; website?: string }) {
    profile.value.author = p.author
    profile.value.email = p.email
    profile.value.website = p.website || ''
  }

  return { profile, remember }
}
