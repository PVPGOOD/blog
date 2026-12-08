# syntax=docker/dockerfile:1
# 管理后台镜像：Node 构建静态文件 → Caddy 提供页面并把 /api/* 反代到后端（同源，会话 Cookie 可用）。
# 由 ci/deploy-local.ps1 在部署机上构建，不推送到 registry（后台只在内网使用）。
ARG NODE_IMAGE=node:24-alpine
ARG CADDY_IMAGE=caddy:2.10-alpine

FROM ${NODE_IMAGE} AS build
WORKDIR /src
# vite.config.ts 读 CI_COMMIT_SHA 作为构建信息（容器里没有 .git）
ARG GIT_COMMIT=
ENV CI_COMMIT_SHA=${GIT_COMMIT}
COPY package.json package-lock.json ./
COPY blog/package.json blog/package.json
COPY blog-dashboard/package.json blog-dashboard/package.json
COPY blog-common/package.json blog-common/package.json
RUN npm ci --workspace blog-dashboard --workspace blog-common --no-audit --no-fund
COPY knip.json ./
COPY blog-dashboard/ blog-dashboard/
COPY blog-common/ blog-common/
# 类型检查（含未使用变量）、死代码（knip）、重复代码（jscpd），不通过就不部署
RUN npm run check -w blog-common && npm run build -w blog-common \
    && npm run check -w blog-dashboard && npm run build -w blog-dashboard

FROM ${CADDY_IMAGE}
COPY blog-dashboard/Caddyfile /etc/caddy/Caddyfile
COPY --from=build /src/blog-dashboard/dist /srv
EXPOSE 80
