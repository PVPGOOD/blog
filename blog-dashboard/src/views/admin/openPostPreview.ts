import { postPreviewChannel, postPreviewPath, type PostPreviewMessage, type PreviewPost } from '@blog/common'
import { fetchAdminPost } from '@/api/content'
import { formatApiError } from '@/api/http'

export function createPostPreview(siteUrl: string) {
  if (!URL.canParse(siteUrl) || !/^https?:\/\//i.test(siteUrl)) return
  const url = new URL(postPreviewPath, siteUrl)
  const nonce = Array.from(crypto.getRandomValues(new Uint8Array(16)), (byte) => byte.toString(16).padStart(2, '0')).join('')
  url.hash = new URLSearchParams({ nonce, origin: location.origin }).toString()
  return { url, nonce }
}

export function openPostPreview(siteUrl: string, loadPost: () => Promise<PreviewPost>): string | undefined {
  const preview = createPostPreview(siteUrl)
  if (!preview) return '请配置前台地址后再预览。'
  const { url, nonce } = preview
  const tab = window.open(url, '_blank')
  if (!tab) return '预览窗口被浏览器拦截。'

  const controller = new AbortController()
  const timeout = window.setTimeout(() => controller.abort(), 30_000)
  window.addEventListener('message', async (event: MessageEvent<PostPreviewMessage>) => {
    if (event.source !== tab || event.origin !== url.origin || event.data?.channel !== postPreviewChannel ||
        event.data.kind !== 'ready' || event.data.nonce !== nonce) return
    controller.abort()
    window.clearTimeout(timeout)

    const result: PostPreviewMessage = { channel: postPreviewChannel, kind: 'result', nonce }
    try {
      result.post = await loadPost()
    } catch (error) {
      result.error = formatApiError(error, '无法加载预览')
    }
    tab.postMessage(result, url.origin)
  }, { signal: controller.signal })
}

export async function loadSyncedPreview(id: string): Promise<PreviewPost> {
  const detail = await fetchAdminPost(id)
  const { post } = detail
  return {
    slug: post.slug,
    title: post.title,
    subtitle: detail.subtitle ?? undefined,
    description: detail.summary,
    date: (post.publishedAt ?? post.publishAt ?? post.updatedAt).slice(0, 10),
    updated: post.updatedAt,
    category: post.category ?? undefined,
    tags: post.tags,
    featured: post.featured,
    readingTime: detail.readingMinutes,
    coverImageUrl: detail.coverImageUrl ?? undefined,
    content: detail.contentMd,
  }
}
