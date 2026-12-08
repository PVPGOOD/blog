#!/usr/bin/env bash
# 在 WSL 里构建后端镜像：复用 WSL 的 dotnet SDK、NuGet 缓存和代理做 NativeAOT 发布（需要 clang），
# 再把单个可执行文件打进本地已有的 runtime-deps 镜像，容器里不做 restore。
#
# 需以登录 shell 运行（~/.profile 提供 dotnet，/etc/profile.d/proxy.sh 提供代理）：
#   wsl -d Debian -- bash -l blog.backend/scripts/build-image.sh
set -euo pipefail

backend_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
repo_dir="$(dirname "$backend_dir")"
work_dir="${BLOG_BUILD_DIR:-$HOME/.cache/blog-monorepo}"
image="${BLOG_API_IMAGE:-blog-api:latest}"

command -v dotnet >/dev/null || { echo "dotnet not found; run with 'bash -l'" >&2; exit 1; }

# 拷到 WSL 原生文件系统再构建：比直接在 /mnt/c 上快得多，
# 也不会和 Windows 侧共用 dist/obj 导致 project.assets.json 互相覆盖
mkdir -p "$work_dir/backend"
rsync -a --delete \
    --exclude dist/ --exclude bin/ --exclude obj/ --exclude .artifacts/ --exclude tests/ \
    --exclude Data/ --exclude logs/ --exclude .git/ --exclude .vs/ --exclude .idea/ \
    "$backend_dir/" "$work_dir/backend/"
mkdir -p "$work_dir/blog-content-template"
rsync -a --delete --exclude .git/ \
    "$repo_dir/blog-content-template/" "$work_dir/blog-content-template/"

# 复用 Windows 侧的 NuGet 缓存作为 fallback folder：
# 解析顺序为 WSL ~/.nuget/packages → Windows 缓存（命中即直接引用，不下载也不查网络）→ nuget.org。
# 只要 Windows 上编译过这个项目，WSL 这边就不需要重新下载任何包。
restore_args=()
win_nuget="${WIN_NUGET_PACKAGES:-}"
if [ -z "$win_nuget" ] && command -v cmd.exe >/dev/null; then
    win_profile="$(cd /mnt/c && cmd.exe /c 'echo %USERPROFILE%' 2>/dev/null | tr -d '\r')"
    [ -n "$win_profile" ] && win_nuget="$(wslpath -u "$win_profile")/.nuget/packages"
fi
if [ -n "$win_nuget" ] && [ -d "$win_nuget" ]; then
    echo "NuGet fallback folder: $win_nuget"
    restore_args+=("-p:RestoreFallbackFolders=$win_nuget")
fi

command -v clang >/dev/null || { echo "clang not found (NativeAOT needs it): sudo apt install clang zlib1g-dev" >&2; exit 1; }

rm -rf "$work_dir/publish"
dotnet publish "$work_dir/backend/src/Blog.Api/Blog.Api.csproj" \
    --configuration Release \
    --runtime linux-x64 \
    --output "$work_dir/publish" \
    "${restore_args[@]}"

docker build --file "$backend_dir/Dockerfile" --tag "$image" "$work_dir/publish"
echo "built $image"
