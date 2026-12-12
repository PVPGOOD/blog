export interface PreviewPost {
  slug: string
  title: string
  subtitle?: string
  description: string
  date: string
  updated?: string
  category?: string
  tags: string[]
  featured?: boolean
  readingTime: number
  coverImageUrl?: string
  content: string
  imageSources?: Record<string, string>
}

export const postPreviewPath = '/preview/post'
export const postPreviewChannel = 'blog-post-preview'

export type PostPreviewMessage =
  | { channel: typeof postPreviewChannel; nonce: string; kind: 'ready' }
  | { channel: typeof postPreviewChannel; nonce: string; kind: 'result'; post?: PreviewPost; error?: string }
