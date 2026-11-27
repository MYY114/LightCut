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

    $version = "1.0.0"
    $match = Select-String -Path $csproj -Pattern '<Version>([^<]+)</Version>' | Select-Object -First 1
    if ($match) { $version = $match.Matches[0].Groups[1].Value }

    $name = "LightCut-$version-$Runtime"
    $outDir = Join-Path $root "dist\$name"
    if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }

    $selfContainedArg = if ($SelfContained) { "true" } else { "false" }

    Write-Host "==> 发布 $name（self-contained=$selfContainedArg）" -ForegroundColor Cyan
    dotnet publish $csproj `
        -c Release `
        -r $Runtime `
        --self-contained $selfContainedArg `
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
