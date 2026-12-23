#Requires -Version 7.0
<#
    LightCut 一键发布脚本

    用法：
      .\build.ps1                     # 框架依赖发布（需要目标机装 .NET 9 Desktop Runtime）
      .\build.ps1 -SelfContained      # 自带运行时，体积约 150 MB
      .\build.ps1 -SkipZip            # 只出目录，不打包 zip
      .\build.ps1 -Runtime win-arm64  # 指定 RID
#>
param(
    [ValidatePattern('^win-(x64|arm64|x86)$')]
    [string]$Runtime = "win-x64",
    [switch]$SelfContained,
    [switch]$SkipZip
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
Push-Location $root

try {
    $csproj = Join-Path $root "src\LightCut\LightCut.csproj"
    if (-not (Test-Path $csproj)) { throw "找不到工程文件：$csproj" }

    $version = ([xml](Get-Content -LiteralPath $csproj -Raw)).Project.PropertyGroup.Version
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "无效的版本号：$version" }

    $name = "LightCut-$version-$Runtime"
    $outDir = Join-Path $root "dist\$name"
    $dist = [IO.Path]::GetFullPath((Join-Path $root "dist"))
    if (Test-Path -LiteralPath $outDir) {
        $old = Get-Item -LiteralPath $outDir
        if ($old.Parent.FullName -ne $dist -or $old.LinkType -or (Get-Item -LiteralPath $dist).LinkType) {
            throw "请检查发布目录：$outDir"
        }
        Remove-Item -LiteralPath $old.FullName -Recurse -Force
    }

    $selfContainedArg = if ($SelfContained) { "true" } else { "false" }

    Write-Host "==> 发布 $name（self-contained=$selfContainedArg）" -ForegroundColor Cyan
    dotnet publish $csproj `
        -c Release `
        -r $Runtime `
        --self-contained $selfContainedArg `
        -p:DebugType=None `
        -o $outDir `
        --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish 失败（exit $LASTEXITCODE）" }

    foreach ($file in @("README.md", "ABOUT.md", "LICENSE")) {
        $src = Join-Path $root $file
        if (Test-Path $src) { Copy-Item $src -Destination $outDir -Force }
    }

    $exe = Join-Path $outDir "LightCut.exe"
    if (-not (Test-Path $exe)) { throw "发布目录里没有 LightCut.exe" }
    $sizeMb = [math]::Round(((Get-ChildItem $outDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB), 1)
    Write-Host "==> 完成：$outDir（$sizeMb MB）" -ForegroundColor Green

    if (-not $SkipZip) {
        $zip = Join-Path $root "dist\$name.zip"
        if (Test-Path $zip) { Remove-Item $zip -Force }
        Compress-Archive -Path (Join-Path $outDir "*") -DestinationPath $zip -CompressionLevel Optimal
        $zipMb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
        Write-Host "==> 打包：$zip（$zipMb MB）" -ForegroundColor Green
    }
}
finally {
    Pop-Location
}
