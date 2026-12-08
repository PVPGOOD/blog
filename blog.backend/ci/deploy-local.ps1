param(
    [string]$DeployDir = $env:DEPLOY_DIR
)

# 拉取刚推送的后端镜像并滚动更新本机栈。运行在 Windows CI agent（local backend）上，
# 该机器有 Docker Desktop，且能访问部署目录。部署目录需事先准备好：
#   docker-compose.yml  ← 仓库里的 compose.deploy.yaml
#   .env                ← 按 .env.example 填写（至少 POSTGRES_PASSWORD；ADMIN_GATEWAY_KEY 缺失时本脚本自动生成）
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if ([string]::IsNullOrWhiteSpace($DeployDir)) {
    $DeployDir = Join-Path $env:USERPROFILE 'Desktop\docker\blog-backend'
}
if (-not (Test-Path -LiteralPath $DeployDir)) {
    throw "Deploy directory not found: $DeployDir"
}
$composeFile = Join-Path $DeployDir 'docker-compose.yml'
if (-not (Test-Path -LiteralPath $composeFile)) {
    throw "Compose file not found: $composeFile (copy compose.deploy.yaml from the repository)"
}

Write-Host "==> deploying from $DeployDir"

# ---- 内网网关密钥（ADMIN_GATEWAY_KEY）----
# .env 里没有（或少于 32 字符）时生成一个随机值追加进去；日志不输出密钥本身。
# blog-dashboard 的部署脚本从同一个 .env 读取，注入内网 Caddy。
$envFile = Join-Path $DeployDir '.env'
if (-not (Test-Path -LiteralPath $envFile)) {
    throw ".env not found: $envFile (create it from .env.example)"
}
$existingKey = $null
foreach ($line in Get-Content -LiteralPath $envFile) {
    if ($line -match '^\s*ADMIN_GATEWAY_KEY\s*=\s*(.*)$') {
        $existingKey = $Matches[1].Trim().Trim('"').Trim("'")
    }
}
if (-not $existingKey -or $existingKey.Length -lt 32) {
    $bytes = New-Object byte[] 32
    [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $newKey = -join ($bytes | ForEach-Object { $_.ToString('x2') })
    $content = Get-Content -LiteralPath $envFile -Raw
    if ($existingKey -ne $null) {
        # 已有但太短：替换该行
        $content = [regex]::Replace($content, '(?m)^\s*ADMIN_GATEWAY_KEY\s*=.*$', "ADMIN_GATEWAY_KEY=$newKey")
    }
    else {
        if ($content.Length -gt 0 -and -not $content.EndsWith("`n")) { $content += "`r`n" }
        $content += "`r`n# 内网网关密钥（部署脚本自动生成）：管理后台 Caddy 反代时注入 X-Admin-Gateway，公网请求后台接口一律 404`r`nADMIN_GATEWAY_KEY=$newKey`r`n"
    }
    [System.IO.File]::WriteAllText($envFile, $content, (New-Object System.Text.UTF8Encoding($false)))
    Write-Host '==> ADMIN_GATEWAY_KEY generated and saved to .env'
}
else {
    Write-Host '==> ADMIN_GATEWAY_KEY present in .env'
}

# 旧版部署目录的 docker-compose.yml 可能没有把密钥传给容器：用 override 文件补上（不改动原 compose 文件）。
# docker compose 在目录里手动执行时也会自动加载 docker-compose.override.yml。
$overrideFile = Join-Path $DeployDir 'docker-compose.override.yml'
$overrideMarker = '# managed-by: blog-backend ci/deploy-local.ps1'
$composeFiles = @('-f', $composeFile)
$composeText = Get-Content -LiteralPath $composeFile -Raw
if ($composeText -notmatch 'AdminGateway__Key') {
    if ((Test-Path -LiteralPath $overrideFile) -and ((Get-Content -LiteralPath $overrideFile -Raw) -notmatch [regex]::Escape($overrideMarker))) {
        throw "$overrideFile exists and is not managed by this script; add 'AdminGateway__Key: `${ADMIN_GATEWAY_KEY:-}' to the api service environment manually."
    }
    $override = @"
$overrideMarker
# 把 .env 的 ADMIN_GATEWAY_KEY 传给后端容器（docker-compose.yml 是旧版本、没有这一项时由部署脚本生成）
services:
  api:
    environment:
      AdminGateway__Key: `${ADMIN_GATEWAY_KEY:-}
"@
    [System.IO.File]::WriteAllText($overrideFile, $override, (New-Object System.Text.UTF8Encoding($false)))
    Write-Host "==> wrote $overrideFile"
}
if (Test-Path -LiteralPath $overrideFile) {
    $composeFiles += @('-f', $overrideFile)
}

# 部署构建步骤刚推送的 <sha>-amd64 镜像（不等 semver tag 写完）。版本号已在镜像环境变量里。
$commitSha = $env:CI_COMMIT_SHA
try {
    $head = & git rev-parse HEAD 2>$null
    if ($LASTEXITCODE -eq 0 -and $head) { $commitSha = $head.Trim() }
}
catch { }
if ($commitSha) {
    $env:BACKEND_TAG = "$($commitSha.Substring(0, 8))-amd64"
    Write-Host "==> BACKEND_TAG=$($env:BACKEND_TAG)"
}

Push-Location $DeployDir
try {
    docker compose @composeFiles pull
    if ($LASTEXITCODE -ne 0) { throw "docker compose pull failed (exit $LASTEXITCODE)" }

    docker compose @composeFiles up -d --remove-orphans
    if ($LASTEXITCODE -ne 0) { throw "docker compose up failed (exit $LASTEXITCODE)" }

    # 等待健康检查通过：迁移失败或配置错误时让部署失败，而不是悄悄留下一个重启循环的容器
    $deadline = (Get-Date).AddMinutes(3)
    do {
        Start-Sleep -Seconds 5
        $status = (docker inspect --format '{{.State.Health.Status}}' blog-api 2>$null)
        Write-Host "==> blog-api health: $status"
    } while ($status -ne 'healthy' -and (Get-Date) -lt $deadline)

    docker compose @composeFiles ps
    if ($status -ne 'healthy') {
        docker compose @composeFiles logs --tail 80 api
        throw "blog-api did not become healthy"
    }
}
finally {
    Pop-Location
}

Write-Host '==> deploy finished'
