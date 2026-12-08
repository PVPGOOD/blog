#!/usr/bin/env bash
# 从同一 monorepo 的指定提交同步 Blog 插件文件，并更新 template.json 里记录的插件版本。
# 用 git archive 导出已提交的内容，保证与插件发布版本逐字节一致。
#
#   bash blog-content-template/scripts/sync-plugin.sh [ref，默认 HEAD]
set -euo pipefail

ref="${1:-HEAD}"
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
dest="$root/.obsidian/plugins/myblog"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

git -C "$(dirname "$root")" archive --format=tar "$ref:blog-obsidian" main.js manifest.json | tar -x -C "$tmp"
mkdir -p "$dest"
cp "$tmp/main.js" "$tmp/manifest.json" "$dest/"

version="$(sed -n 's/.*"version": *"\([^"]*\)".*/\1/p' "$dest/manifest.json" | head -n 1)"
sed -i "s/\"plugin\": *\"[^\"]*\"/\"plugin\": \"$version\"/" "$root/template.json"

echo "已同步 Blog $version（$ref）→ .obsidian/plugins/myblog/"
echo "接下来：更新 template.json 的 version 与 CHANGELOG.md，再提交模板"
