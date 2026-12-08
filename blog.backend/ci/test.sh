#!/usr/bin/env bash
# 运行不依赖 Docker 的测试：单元测试 + 架构测试。
# Blog.Api.Tests 使用 Testcontainers 启动 PostgreSQL，需要 Docker 守护进程；
# native Linux agent 上没有 Docker，所以这里不跑，发布前请在本机执行完整的 dotnet test。
set -euo pipefail

. "$(dirname "$0")/lib.sh"

dotnet test tests/Blog.UnitTests/Blog.UnitTests.csproj -c Release --nologo
dotnet test tests/Blog.ArchitectureTests/Blog.ArchitectureTests.csproj -c Release --nologo
