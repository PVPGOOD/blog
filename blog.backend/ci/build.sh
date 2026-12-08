#!/usr/bin/env bash
# NativeAOT 发布 Blog.Api（linux-x64），输出到 artifacts/api：单个可执行文件 + appsettings.json + 审查词库。
# 只负责编译，镜像组装见 ci/package.sh。需要 clang 与 llvm-objcopy（native Linux agent 已具备）。
set -euo pipefail

. "$(dirname "$0")/lib.sh"

artifact_root="$PWD/artifacts/api"
rm -rf "$artifact_root"
mkdir -p "$artifact_root"

dotnet publish src/Blog.Api/Blog.Api.csproj \
  -c Release \
  -r linux-x64 \
  -p:ObjCopyName=llvm-objcopy \
  -p:SourceRevisionId="$(resolve_commit_sha)" \
  -o "$artifact_root"

test -x "$artifact_root/Blog.Api"
file "$artifact_root/Blog.Api" || true
echo "== published $(du -sh "$artifact_root" | cut -f1) to $artifact_root"
