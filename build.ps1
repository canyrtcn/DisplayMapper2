param(
    [switch]$NativeAotAgent = $false,
    [switch]$PackageZip = $false
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$dist = Join-Path $root "dist"

Write-Host "=== Building DisplayMapper 2 ===" -ForegroundColor Cyan

if (Test-Path $dist) {
    Remove-Item $dist -Recurse -Force
}
New-Item -ItemType Directory -Path $dist -Force | Out-Null

# 1. Run unit & CCD tests
Write-Host "`n[1/3] Running test suite..." -ForegroundColor Yellow
dotnet run --project "$root\tests\DisplayMapper2.Tests\DisplayMapper2.Tests.csproj" -c Release
if ($LASTEXITCODE -ne 0) { throw "Tests failed!" }

# 2. Publish WPF Desktop App (ReadyToRun, framework-dependent .NET 10 — tiny & fast)
Write-Host "`n[2/3] Publishing DisplayMapper2 GUI..." -ForegroundColor Yellow
dotnet publish "$root\src\DisplayMapper2.App\DisplayMapper2.App.csproj" `
    -c Release -r win-x64 --self-contained false `
    -p:PublishReadyToRun=true `
    -p:DebugType=none -p:DebugSymbols=false `
    -o "$dist"
if ($LASTEXITCODE -ne 0) { throw "GUI publish failed!" }

# 3. Publish Background Agent (NativeAOT if toolchain available, else ReadyToRun)
$agentStage = Join-Path $root "publish_agent_tmp"
if (Test-Path $agentStage) { Remove-Item $agentStage -Recurse -Force }

$aotOk = $false
if ($NativeAotAgent) {
    Write-Host "`n[3/3] Publishing DisplayMapper2.Agent with NativeAOT..." -ForegroundColor Yellow
    dotnet publish "$root\src\DisplayMapper2.Agent\DisplayMapper2.Agent.csproj" `
        -c Release -r win-x64 `
        -p:PublishAot=true `
        -p:StripSymbols=true `
        -p:OptimizationPreference=Speed `
        -o "$agentStage"
    if ($LASTEXITCODE -eq 0 -and (Test-Path "$agentStage\DisplayMapper2.Agent.exe")) {
        Copy-Item "$agentStage\DisplayMapper2.Agent.exe" "$dist\DisplayMapper2.Agent.exe" -Force
        $aotOk = $true
        Write-Host "NativeAOT agent built successfully!" -ForegroundColor Green
    } else {
        Write-Host "NativeAOT publish unavailable, falling back to ReadyToRun..." -ForegroundColor DarkYellow
    }
}

if (-not $aotOk) {
    Write-Host "`n[3/3] Publishing DisplayMapper2.Agent (ReadyToRun)..." -ForegroundColor Yellow
    dotnet publish "$root\src\DisplayMapper2.Agent\DisplayMapper2.Agent.csproj" `
        -c Release -r win-x64 --self-contained false `
        -p:PublishReadyToRun=true `
        -p:DebugType=none -p:DebugSymbols=false `
        -o "$dist"
    if ($LASTEXITCODE -ne 0) { throw "Agent publish failed!" }
}

if (Test-Path $agentStage) { Remove-Item $agentStage -Recurse -Force }

Write-Host "`n=== Build Complete: $dist ===" -ForegroundColor Green
Get-ChildItem $dist | Select-Object Name, @{N='SizeKB';E={[math]::Round($_.Length/1KB,1)}} | Format-Table -AutoSize

if ($PackageZip) {
    $zipPath = Join-Path $root "DisplayMapper2-win-x64.zip"
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    Compress-Archive -Path "$dist\*" -DestinationPath $zipPath -CompressionLevel Optimal
    Write-Host "Release archive created: $zipPath ($([math]::Round((Get-Item $zipPath).Length/1MB,2)) MB)" -ForegroundColor Cyan
}
