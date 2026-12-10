export function previewMediaUrl(url: string, origin: string): string {
  return /^\/media\/[a-f0-9]{64}\.[a-z0-9]+$/i.test(url) ? new URL(url, origin).href : url
}
