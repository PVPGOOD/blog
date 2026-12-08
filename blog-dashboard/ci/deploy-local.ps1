param(
    [string]$DeployDir = $env:DEPLOY_DIR
)

# 在部署机（Windows agent，Docker Desktop）上构建管理后台镜像并启动。后台只在内网使用，镜像不推送 registry。
#
#   1. docker build → blog-dashboard:<短 SHA> 与 :latest
#   2. 把 compose.deploy.yaml 复制为部署目录下的 docker-compose.yml（目录不存在则创建）
#   3. docker compose up -d，并确认页面与 /api/health（经 Caddy 反代到后端）都可访问
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if ([string]::IsNullOrWhiteSpace($DeployDir)) {
    throw 'DEPLOY_DIR is not set'
}

$port = if ($env:DASHBOARD_PORT) { $env:DASHBOARD_PORT } else { '31081' }
$backendEnv = if ($env:BACKEND_ENV_FILE) { $env:BACKEND_ENV_FILE } else { Join-Path (Split-Path -Parent $DeployDir) 'blog-backend\.env' }
$dashboardDir = Split-Path -Parent $PSScriptRoot
$repoDir = Split-Path -Parent $dashboardDir

# 网关密钥只维护一份：读取后端部署目录 .env 的 ADMIN_GATEWAY_KEY，注入 Caddy（反代时写入 X-Admin-Gateway）
if (-not (Test-Path -LiteralPath $backendEnv)) {
    throw "Backend .env not found: $backendEnv (set BACKEND_ENV_FILE if the backend is deployed elsewhere)"
}
$gatewayKey = $null
foreach ($line in Get-Content -LiteralPath $backendEnv) {
    if ($line -match '^\s*ADMIN_GATEWAY_KEY\s*=\s*(.*)$') {
        $gatewayKey = $Matches[1].Trim().Trim('"').Trim("'")
    }
}
if (-not $gatewayKey -or $gatewayKey.Length -lt 32) {
    throw "ADMIN_GATEWAY_KEY is missing or shorter than 32 characters in $backendEnv. Add it, run 'docker compose up -d' in the backend directory, then re-run this pipeline."
}
$env:ADMIN_GATEWAY_KEY = $gatewayKey
Write-Host "==> gateway key loaded from $backendEnv"

$network = if ($env:BACKEND_NETWORK) { $env:BACKEND_NETWORK } else { 'blog_default' }

$commitSha = $env:CI_COMMIT_SHA
try {
    $head = & git -C $repoDir rev-parse HEAD 2>$null
    if ($LASTEXITCODE -eq 0 -and $head) { $commitSha = $head.Trim() }
}
catch { }
if (-not $commitSha) { throw 'cannot resolve commit sha' }
$shortSha = $commitSha.Substring(0, 8)
$image = "blog-dashboard:$shortSha"

Write-Host "==> building $image"
docker build --file (Join-Path $dashboardDir 'Dockerfile') --tag $image --tag 'blog-dashboard:latest' --build-arg "GIT_COMMIT=$commitSha" $repoDir
if ($LASTEXITCODE -ne 0) { throw "docker build failed (exit $LASTEXITCODE)" }

docker network inspect $network *> $null
if ($LASTEXITCODE -ne 0) {
    throw "Docker network '$network' not found. Deploy blog-backend first (its compose project 'blog' creates blog_default), or set BACKEND_NETWORK."
}

New-Item -ItemType Directory -Force -Path $DeployDir | Out-Null
$composeFile = Join-Path $DeployDir 'docker-compose.yml'
Copy-Item -LiteralPath (Join-Path $dashboardDir 'compose.deploy.yaml') -Destination $composeFile -Force
Write-Host "==> compose file: $composeFile"

$env:DASHBOARD_IMAGE = $image
Push-Location $DeployDir
try {
    docker compose -f $composeFile up -d --remove-orphans
    if ($LASTEXITCODE -ne 0) { throw "docker compose up failed (exit $LASTEXITCODE)" }

    # 页面与 API 反代都要通：/api/health 经 Caddy 转到 blog-api
    $deadline = (Get-Date).AddMinutes(1)
    $ok = $false
    do {
        Start-Sleep -Seconds 3
        try {
            $page = Invoke-WebRequest -UseBasicParsing -TimeoutSec 5 "http://127.0.0.1:$port/"
            $health = Invoke-WebRequest -UseBasicParsing -TimeoutSec 5 "http://127.0.0.1:$port/api/health"
            Write-Host "==> page $($page.StatusCode), api $($health.StatusCode) $($health.Content)"
            $ok = ($page.StatusCode -eq 200 -and $health.StatusCode -eq 200)
        }
        catch {
            Write-Host "==> waiting: $($_.Exception.Message)"
        }
    } while (-not $ok -and (Get-Date) -lt $deadline)

    # 网关密钥是否与后端一致：经 Caddy 访问 /api/ready 应得到 scope=admin。
    # 未就绪时状态码为 503，Windows PowerShell 5.1 会抛出 WebException，从异常里读取响应内容
    if ($ok) {
        $readyBody = $null
        $readyStatus = 0
        try {
            $resp = Invoke-WebRequest -UseBasicParsing -TimeoutSec 5 "http://127.0.0.1:$port/api/ready"
            $readyStatus = [int]$resp.StatusCode
            $readyBody = $resp.Content
        }
        catch [System.Net.WebException] {
            if ($_.Exception.Response) {
                $readyStatus = [int]$_.Exception.Response.StatusCode
                $reader = New-Object System.IO.StreamReader($_.Exception.Response.GetResponseStream())
                $readyBody = $reader.ReadToEnd()
                $reader.Dispose()
            }
        }
        catch {
            # PowerShell 7：非 2xx 抛 HttpResponseException，内容在 ErrorDetails
            if ($_.Exception.Response) { $readyStatus = [int]$_.Exception.Response.StatusCode }
            if ($_.ErrorDetails) { $readyBody = $_.ErrorDetails.Message }
        }

        $report = $null
        if ($readyBody) { try { $report = $readyBody | ConvertFrom-Json } catch { } }
        if (-not $report -or -not ($report.PSObject.Properties.Name -contains 'scope')) {
            Write-Warning "Backend has no /api/ready yet (HTTP $readyStatus, older version); gateway check skipped."
        }
        else {
            Write-Host "==> ready=$($report.ready) scope=$($report.scope) (HTTP $readyStatus)"
            if ($report.scope -ne 'admin') {
                throw "Gateway key rejected by backend (scope=$($report.scope)). Make sure the backend was restarted after setting ADMIN_GATEWAY_KEY."
            }
            foreach ($check in $report.checks) {
                if (-not $check.ok) { Write-Host "==> not ready: $($check.key) - $($check.detail)" }
            }
        }
    }

    docker compose -f $composeFile ps
    if (-not $ok) {
        docker compose -f $composeFile logs --tail 60 dashboard
        throw 'blog-dashboard did not become ready'
    }
}
finally {
    Pop-Location
}

# 只保留当前与 latest，清理旧的按 SHA 打标的镜像
docker images blog-dashboard --format '{{.Tag}}' | Where-Object { $_ -ne $shortSha -and $_ -ne 'latest' } | ForEach-Object {
    docker rmi "blog-dashboard:$_" *> $null
}

Write-Host "==> deploy finished: http://<this-host>:$port/"
