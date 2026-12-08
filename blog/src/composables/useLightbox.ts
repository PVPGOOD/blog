import { reactive } from 'vue'

interface LightboxItem {
  src: string
  alt?: string
}

interface LightboxState {
  open: boolean
  items: LightboxItem[]
  index: number
}

const state = reactive<LightboxState>({
  open: false,
  items: [],
  index: 0,
})

export function useLightbox() {
  function openSingle(src: string, alt?: string) {
    state.items = [{ src, alt }]
    state.index = 0
    state.open = true
  }

  function open(items: LightboxItem[], index = 0) {
    state.items = items
    state.index = Math.max(0, Math.min(index, items.length - 1))
    state.open = true
  }

  function close() {
    state.open = false
  }

  function next() {
    if (state.items.length <= 1) return
    state.index = (state.index + 1) % state.items.length
  }

  function prev() {
    if (state.items.length <= 1) return
    state.index = (state.index - 1 + state.items.length) % state.items.length
  }

  return { state, open, openSingle, close, next, prev }
}
