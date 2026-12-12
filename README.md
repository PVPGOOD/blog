# Blog

[下载](https://github.com/PVPGOOD/blog/releases) · v0.4.0 AOT

- Windows：[x64](https://github.com/PVPGOOD/blog/releases/download/v0.4.0/blog-api-v0.4.0-win-x64-aot.zip) · [ARM64](https://github.com/PVPGOOD/blog/releases/download/v0.4.0/blog-api-v0.4.0-win-arm64-aot.zip)
- Linux：[x64](https://github.com/PVPGOOD/blog/releases/download/v0.4.0/blog-api-v0.4.0-linux-x64-aot.tar.gz) · [ARM64](https://github.com/PVPGOOD/blog/releases/download/v0.4.0/blog-api-v0.4.0-linux-arm64-aot.tar.gz)
- [OCI 镜像](https://github.com/PVPGOOD/blog/pkgs/container/blog)：Linux（amd64 / arm64）

## Podman 快速开始

需要 Podman、Bash 和 OpenSSL。

```bash
image=ghcr.io/pvpgood/blog:stable
db_password=$(openssl rand -hex 24)
db="Host=blog-local-db;Database=blog;Username=blog;Password=$db_password"

podman network create blog-local
podman run -d --name blog-local-db --network blog-local \
  -e POSTGRES_DB=blog -e POSTGRES_USER=blog -e "POSTGRES_PASSWORD=$db_password" \
  -v blog-local-pgdata:/var/lib/postgresql/data \
  --health-cmd 'pg_isready -h 127.0.0.1 -U blog -d blog' --health-interval 2s \
  docker.io/library/postgres:16-alpine
podman wait --condition=healthy blog-local-db

read -rsp '管理员密码（至少 8 位）：' admin_password; printf '\n'
podman run --rm --network blog-local -e "ConnectionStrings__Blog=$db" \
  "$image" create-admin --email admin@example.com --password "$admin_password"
unset admin_password

podman run -d --name blog-local-api --network blog-local -p 127.0.0.1:31080:8080 \
  -e "ConnectionStrings__Blog=$db" -e Site__SiteUrl=http://localhost:31080 \
  -v blog-local-keys:/data/keys -v blog-local-drafts:/data/drafts "$image"
```

打开 [localhost:31080](http://localhost:31080/)。

## 贡献者

<a href="https://github.com/PVPGOOD/blog/graphs/contributors">
  <img src="https://contrib.rocks/image?repo=PVPGOOD/blog" alt="贡献者" />
</a>

## 许可证

[Apache-2.0](LICENSE)
