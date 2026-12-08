import { computed, onMounted, ref } from 'vue'
import {
  useGuestbook,
  useGuestbookVotes,
  isOwnEntry,
  type GuestEntry,
} from '@/composables/useGuestbook'
import { useAuthorProfile } from '@/composables/useAuthorProfile'
import { useAuth } from '@/composables/useAuth'
import { useSeo } from '@/composables/useSeo'
import { pageText } from '@/site/profile'
import { avatarHue, avatarLetter, relativeTime } from '@blog/common'

export function useGuestbookView() {
  const { entries, totalCount, loading, error, addEntry, removeEntry } = useGuestbook()
  const { vote } = useGuestbookVotes()
  const { state: auth, ensureInit } = useAuth()
  onMounted(() => { void ensureInit() })

  const currentUser = computed(() => auth.user)

  const { profile, remember } = useAuthorProfile('guestbook')

  const submitting = ref(false)
  const submitError = ref('')

  async function onSubmit(payload: {
    author: string
    email: string
    website?: string
    content: string
  }) {
    if (submitting.value) return
    submitError.value = ''
    submitting.value = true
    try {
      await addEntry(payload)
      remember(payload)
    } catch (e) {
      submitError.value = (e as Error).message
    } finally {
      submitting.value = false
    }
  }

  async function onRemove(id: number) {
    if (!confirm('确定要删除这条留言吗？')) return
    try {
      await removeEntry(id)
    } catch (e) {
      submitError.value = (e as Error).message
    }
  }

  const guidelinesOpen = ref(false)

  /* 倒序展示，最新留言置顶 */
  const sortedEntries = computed(() =>
    [...entries.value].sort((a, b) => b.id - a.id)
  )

  function authorSeed(e: GuestEntry): string {
    return `${e.author}::${e.serverId}`
  }

  useSeo(() => ({
    title: pageText('guestbook').title,
    description: pageText('guestbook').seoDescription ?? pageText('guestbook').intro,
  }))

  return {
    totalCount, loading, error, submitting, submitError,
    sortedEntries, currentUser,
    guidelinesOpen,
    profile, vote, isOwnEntry,
    authorSeed, avatarHue, avatarLetter, relativeTime,
    onSubmit, onRemove,
  }
}
