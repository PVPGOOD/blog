#!/usr/bin/env bash
set -euo pipefail

repo="${1:?缺少 GitHub 仓库}"
tag="${2:?缺少发布 tag}"
[[ "$tag" =~ ^v[0-9]+\.[0-9]+\.[0-9]+$ ]]

if ! release=$(gh api "repos/$repo/releases/tags/$tag" \
    --jq '{draft,prerelease,assets:[.assets[].name]}' 2>&1); then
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

artifacts=$(gh api --paginate "repos/$repo/actions/runs/$run_id/artifacts?per_page=100" \
    --jq '.artifacts[] | select(.expired == false and (.name | test("^blog-api-[a-z0-9-]+$"))) | [.id, .name] | @tsv')
[[ -n "$artifacts" ]] || { echo "找不到 $tag 的后端构建产物。" >&2; exit 1; }
existing=$(jq -r '.assets[]' <<< "$release")

staging=$(mktemp -d)
trap 'rm -rf -- "$staging"' EXIT
packages=()
while IFS=$'\t' read -r id name; do
    extension=zip
    if [[ "$name" == blog-api-linux-* ]]; then
        extension=tar.gz
    fi

    filename="$name.$extension"
    if grep -Fqx -- "$filename" <<< "$existing"; then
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
