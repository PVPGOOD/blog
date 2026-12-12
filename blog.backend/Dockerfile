# 运行时镜像（本地构建用）。构建上下文是 scripts/build-image.sh 在 WSL 里产出的
# NativeAOT 发布目录（单个可执行文件 + 配置），不在容器里编译。CI 镜像见 ci/package.sh。业务数据存 PostgreSQL；
# DataProtection 密钥和文章草稿分别挂卷持久化。
FROM mcr.microsoft.com/dotnet/runtime-deps:10.0
WORKDIR /app

ENV ASPNETCORE_HTTP_PORTS=8080
ENV DataProtection__KeysPath=/data/keys
ENV Content__EditorDirectory=/data/drafts

# 预建目录并交给 app 用户：命名卷首次挂载时会继承这个属主
RUN apt-get update && apt-get install -y --no-install-recommends git ca-certificates \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /data/keys /data/drafts && chown -R $APP_UID /data

COPY . ./

USER $APP_UID
EXPOSE 8080

ENTRYPOINT ["/app/Blog.Api"]
