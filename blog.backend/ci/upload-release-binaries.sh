#!/usr/bin/env bash
set -euo pipefail

repo="${1:?缺少 GitHub 仓库}"
tag="${2:?缺少发布 tag}"
[[ "$tag" =~ ^v[0-9]+\.[0-9]+\.[0-9]+$ ]]

if ! release=$(gh api "repos/$repo/releases/tags/$tag" 2>&1); then
    if [[ "${GITHUB_EVENT_NAME:-}" != workflow_dispatch && "$release" == *"(HTTP 404)"* ]]; then
        echo "等待 $tag 的正式 Release。"
        exit 0
    fi
    echo "$release" >&2
    exit 1
fi
if [[ $(jq -r '.draft or .prerelease' <<< "$release") == true ]]; then
    echo "$tag 还不是正式 Release。"
    exit 0
fi

revision=$(git rev-parse --verify "refs/tags/$tag^{commit}")
run_id=$(gh run list --repo "$repo" --workflow ci.yml --branch "$tag" --commit "$revision" \
    --event push --limit 1 --json databaseId --jq '.[0].databaseId // empty')
oci=''
if [[ -n "$run_id" ]]; then
    oci=$(gh run view "$run_id" --repo "$repo" --json jobs --jq '.jobs[] | select(.name == "Publish OCI image") | .conclusion')
fi
if [[ "$oci" != success ]]; then
    echo "等待 $tag 的 OCI 构建完成。"
    if [[ "${GITHUB_EVENT_NAME:-}" == workflow_dispatch ]]; then
        exit 1
    fi
    exit 0
fi

prefix="blog-api-$tag-"
artifacts=$(gh api --paginate "repos/$repo/actions/runs/$run_id/artifacts?per_page=100" \
    | jq -r --arg prefix "$prefix" '.artifacts[] | select(.expired == false and (.name | startswith($prefix))) | [.id, .name] | @tsv')
[[ -n "$artifacts" ]] || { echo "找不到 $tag 的自包含发布产物。" >&2; exit 1; }
staging=$(mktemp -d)
trap 'rm -rf -- "$staging"' EXIT
packages=()
while IFS=$'\t' read -r id name; do
    target="${name#"$prefix"}"
    [[ "$target" =~ ^(linux|win)-(x64|arm64)(-aot)?$ ]]
    extension=zip
    if [[ "$target" == linux-* ]]; then
        extension=tar.gz
    fi

    filename="$name.$extension"
    if jq -e --arg name "$filename" '.assets | any(.name == $name)' <<< "$release" >/dev/null; then
        continue
    fi

    zip="$staging/$name.zip"
    gh api "repos/$repo/actions/artifacts/$id/zip" > "$zip"
    if [[ "$extension" == tar.gz ]]; then
        # Linux 内层归档保留可执行权限，直接提供给下载者。
        unzip -p "$zip" publish.tar.gz > "$staging/$filename"
    fi
    packages+=("$staging/$filename")
done <<< "$artifacts"

if ((${#packages[@]})); then
    gh release upload "$tag" --repo "$repo" "${packages[@]}"
fi

release=$(gh api "repos/$repo/releases/tags/$tag")
original_notes=$(jq -r '.body // ""' <<< "$release")
notes=$(awk '
    /^<!-- blog-downloads:start -->$/ { skip = 1; next }
    /^<!-- blog-downloads:end -->$/ { skip = 0; next }
    !skip && (started || NF) { started = 1; print }
' <<< "$original_notes")

{
    printf '<!-- blog-downloads:start -->\n## 下载地址\n\n'
    printf '| 平台 | AOT（推荐） | JIT 自包含 |\n'
    printf '| --- | --- | --- |\n'
    for target in linux-x64 linux-arm64 win-x64 win-arm64; do
        case "$target" in
            linux-x64) label='Linux x64'; extension=tar.gz ;;
            linux-arm64) label='Linux ARM64'; extension=tar.gz ;;
            win-x64) label='Windows x64'; extension=zip ;;
            win-arm64) label='Windows ARM64'; extension=zip ;;
        esac
        printf '| %s ' "$label"
        for suffix in -aot ''; do
            filename="$prefix$target$suffix.$extension"
            url=$(jq -r --arg name "$filename" '.assets[] | select(.name == $name) | .browser_download_url' <<< "$release")
            if [[ -n "$url" ]]; then
                printf '| [下载](%s) ' "$url"
            else
                printf '| — '
            fi
        done
        printf '|\n'
    done
    printf '\nAOT 无需安装 .NET。\n\n'
    printf 'OCI 镜像（Linux x64 / ARM64）：`ghcr.io/%s:%s`\n' "${repo,,}" "$tag"
    printf '<!-- blog-downloads:end -->\n'
    if [[ -n "$notes" ]]; then
        printf '\n%s\n' "$notes"
    fi
} > "$staging/release-notes.md"

if [[ $(< "$staging/release-notes.md") != "$original_notes" ]]; then
    gh release edit "$tag" --repo "$repo" --notes-file "$staging/release-notes.md" >/dev/null
fi
