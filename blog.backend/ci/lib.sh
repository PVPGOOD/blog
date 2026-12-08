#!/usr/bin/env bash
# CI 公共函数。其他脚本里用 `. "$(dirname "$0")/lib.sh"` 引入。

# dotnet 在 CI 里的通用设置：
# - 不显示首次运行信息、不生成 HTTPS 开发证书、关闭遥测（Woodpecker local 后端每个步骤的 HOME 都是新的，否则每次都会重复执行）
# - NuGet 下载失败时多重试几次：连 nuget.org 不稳定时，运行时包 / NativeAOT 编译器（几十 MB）经常中途断开
# NuGet 包缓存目录（NUGET_PACKAGES）与具体 agent 有关，在 .woodpecker/*.yml 里设置，保证跨次构建复用。
export DOTNET_NOLOGO=1
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
export DOTNET_GENERATE_ASPNET_CERTIFICATE=false
export NUGET_ENHANCED_MAX_NETWORK_TRY_COUNT="${NUGET_ENHANCED_MAX_NETWORK_TRY_COUNT:-10}"
export NUGET_ENHANCED_NETWORK_RETRY_DELAY_MILLISECONDS="${NUGET_ENHANCED_NETWORK_RETRY_DELAY_MILLISECONDS:-2000}"

# 解析实际构建的 commit。附注 tag 时 Gitea 在 CI_COMMIT_SHA 里给的是 tag 对象的 SHA，
# 不是 commit；优先取 tag 指向的 commit，解析失败时退回 CI_COMMIT_SHA。
resolve_commit_sha() {
  local sha="${CI_COMMIT_SHA:-}"
  if [ -n "${CI_COMMIT_TAG:-}" ] && command -v git >/dev/null 2>&1; then
    local resolved
    if resolved="$(git rev-list -n1 "$CI_COMMIT_TAG" 2>/dev/null)" && [ -n "$resolved" ]; then
      sha="$resolved"
    fi
  fi
  if [ -z "$sha" ] && command -v git >/dev/null 2>&1; then
    sha="$(git rev-parse HEAD 2>/dev/null || true)"
  fi
  printf '%s' "$sha"
}

# 8 位短 SHA。
resolve_short_sha() {
  printf '%s' "$(resolve_commit_sha)" | cut -c1-8
}

# 发布版本：semver tag 去掉前缀 v；非 tag 构建用短 SHA。
resolve_version() {
  if [ -n "${CI_COMMIT_TAG:-}" ]; then
    printf '%s' "${CI_COMMIT_TAG#v}"
  else
    resolve_short_sha
  fi
}
