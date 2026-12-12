#!/usr/bin/env bash
# 把 ci/build.sh 的发布结果打成镜像并推送到 zot：
#
#   <registry>/blog/blog-api:<sha>-amd64      每次构建（部署用这个，推送完即可用）
#   <registry>/blog/blog-api:X.Y.Z / latest   semver 正式 tag（预发布 vX.Y.Z-rc.N 只推 X.Y.Z）
#
# 基础镜像复用 domain 项目的 runtime-base（.NET 10 runtime-deps + Npgsql 需要的 libgssapi-krb5-2），
# 打包时安装文章编辑器使用的 Git。registry 以 R2 为存储，写入慢：同一镜像的额外 tag 只是
# 一次 manifest 写入（blob 已存在会跳过上传）。
set -euo pipefail

. "$(dirname "$0")/lib.sh"

REGISTRY="${ZOT_REGISTRY:?请设置容器镜像仓库地址 ZOT_REGISTRY}"
TLS="--tls-verify=false"
BASE_IMAGE="${RUNTIME_BASE_IMAGE:-$REGISTRY/domain/domain-runtime-base:10.0-amd64}"
IMAGE="$REGISTRY/blog/blog-api"

commit_sha="$(resolve_commit_sha)"
short_sha="$(resolve_short_sha)"
version="$(resolve_version)"
build_time="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
[ -n "$short_sha" ] || { echo "cannot resolve commit sha (CI_COMMIT_SHA unset and no git)" >&2; exit 1; }

test -x artifacts/api/Blog.Api || { echo "artifacts/api is empty; run ci/build.sh first" >&2; exit 1; }

tags=("$short_sha-amd64")
if [ -n "${CI_COMMIT_TAG:-}" ]; then
  if [[ ! "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]]; then
    echo "ERROR: tag '$CI_COMMIT_TAG' is not a semver vMAJOR.MINOR.PATCH tag" >&2
    exit 1
  fi
  tags+=("$version")
  [[ "$version" == *-* ]] || tags+=("latest")
fi

export REGISTRY_AUTH_FILE="$PWD/.ci-auth/blog-api.json"
mkdir -p "$(dirname "$REGISTRY_AUTH_FILE")"

# 固定 buildah 存储目录：Woodpecker local 后端每次运行都换一份 HOME，默认存储每次都是空的，
# 于是每次都要从 R2 重拉整个基础镜像（几十 MB，R2 读取慢时能卡几分钟）。指到持久目录后，
# 基础镜像只拉一次，后续构建直接命中本地层。目录取自 agent 的工作根目录，跨运行稳定。
: "${WOODPECKER_BACKEND_LOCAL_TEMP_DIR:=$HOME/woodpecker/work}"
BUILDAH_STORE="${BUILDAH_STORE:-$(dirname "$WOODPECKER_BACKEND_LOCAL_TEMP_DIR")/buildah-cache}"
BUILDAH_ROOT="$BUILDAH_STORE/storage"
BUILDAH_RUNROOT="$BUILDAH_STORE/run"
mkdir -p "$BUILDAH_ROOT" "$BUILDAH_RUNROOT"
buildah() { command buildah --root "$BUILDAH_ROOT" --runroot "$BUILDAH_RUNROOT" "$@"; }

buildah login $TLS "$REGISTRY" -u "$ZOT_USERNAME" -p "$ZOT_PASSWORD" >/dev/null
echo "== login ok (store: $BUILDAH_ROOT)"

ctx="$PWD/.buildah-ctx/api"
rm -rf "$ctx"
mkdir -p "$ctx/app"
cp -a artifacts/api/. "$ctx/app/"

cat > "$ctx/Containerfile" <<EOF
FROM $BASE_IMAGE
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \\
    DataProtection__KeysPath=/data/keys \\
    Content__EditorDirectory=/data/drafts \\
    GIT_COMMIT=$commit_sha \\
    BUILD_TIME=$build_time \\
    APP_VERSION=$version
RUN apt-get update && apt-get install -y --no-install-recommends git ca-certificates \\
    && rm -rf /var/lib/apt/lists/* \\
    && mkdir -p /data/keys /data/drafts && chown -R 1654:1654 /data
COPY --chown=1654:1654 app/ .
USER 1654
EXPOSE 8080
ENTRYPOINT ["/app/Blog.Api"]
EOF

buildah pull $TLS "docker://$BASE_IMAGE" >/dev/null 2>&1 || true
echo "== base cached: $BASE_IMAGE"

local_image="localhost/blog-api:$short_sha-amd64"
buildah bud $TLS -t "$local_image" "$ctx" >/dev/null
echo "== built $local_image ($version)"

for tag in "${tags[@]}"; do
  buildah push $TLS "$local_image" "docker://$IMAGE:$tag" 2>&1 | tail -1
  echo "pushed $IMAGE:$tag"
done

rm -rf "$ctx"
