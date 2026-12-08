import { backendContract, loadBackendDetails } from '@/api/contract'

/**
 * 后端版本与契约状态（整个后台共享）。
 * 状态由每次 API 请求的 X-Api-Version 响应头实时更新；首次调用时额外读一次 /api/version 取 commit、构建时间等详情。
 */
let loaded = false

export function useBackendVersion() {
  if (!loaded) {
    loaded = true
    void loadBackendDetails()
  }
  return backendContract
}
