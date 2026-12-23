#Requires -Version 7.0
<#
    LightCut 安装包构建脚本

    用法：
      .\installer\build-installer.ps1              # 先发布程序，再编译安装包
      .\installer\build-installer.ps1 -SkipPublish # 直接用已有 dist 目录编译
#>
param(
    [switch]$SkipPublish
)

$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$root = Split-Path $here -Parent

if (-not $SkipPublish) {
    Write-Host "==> 先发布程序" -ForegroundColor Cyan
    & (Join-Path $root "build.ps1")
    if ($LASTEXITCODE -ne 0) { throw "build.ps1 失败" }
}

$candidates = @(
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe"
)
$iscc = $null
foreach ($c in $candidates) { if (Test-Path $c) { $iscc = $c; break } }
if (-not $iscc) {
    $cmd = Get-Command iscc -ErrorAction SilentlyContinue
    if ($cmd) { $iscc = $cmd.Source }
}
if (-not $iscc) {
    throw "找不到 ISCC.exe，请先安装 Inno Setup 6（winget install JRSoftware.InnoSetup）"
}

$script = Join-Path $here "LightCut.iss"
Write-Host "==> 编译安装包（$iscc）" -ForegroundColor Cyan
$csproj = Join-Path $root "src\LightCut\LightCut.csproj"
$version = ([xml](Get-Content -LiteralPath $csproj -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "无效的版本号：$version" }
& $iscc "/DMyAppVersion=$version" $script
if ($LASTEXITCODE -ne 0) { throw "ISCC 编译失败（exit $LASTEXITCODE）" }

$setup = Join-Path $root "dist\LightCut-$version-Setup.exe"
if (-not (Test-Path $setup)) { throw "没有生成安装包：$setup" }
$sizeMb = [math]::Round((Get-Item $setup).Length / 1MB, 2)
Write-Host "==> 完成：$setup（$sizeMb MB）" -ForegroundColor Green
