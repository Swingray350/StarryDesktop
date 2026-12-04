<#
.SYNOPSIS
StarryDesktop の自己完結・単一ファイル版リリースパッケージ（ZIP + SHA256SUMS.txt）を生成します。
#>
param(
    [string]$Version = '1.0.0',
    [string]$Runtime = 'win-x64',
    [string]$OutputDir = 'artifacts'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# 先頭の v/V を取り除いて SemVer 形式を検証する
$cleanVersion = $Version.Trim().TrimStart('v', 'V')
if ($cleanVersion -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z\.-]+)?$') {
    throw "Invalid version format: '$Version'. Expected format like '1.0.0' or 'v1.0.0'."
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot 'src\StarryDesktop.App\StarryDesktop.App.csproj'
if (-not (Test-Path -LiteralPath $projectPath)) {
    throw "Project file not found: $projectPath"
}

if ([System.IO.Path]::IsPathRooted($OutputDir)) {
    $outputAbsDir = $OutputDir
}
else {
    $outputAbsDir = Join-Path $repoRoot $OutputDir
}

New-Item -ItemType Directory -Path $outputAbsDir -Force | Out-Null
$outputAbsDir = (Resolve-Path -LiteralPath $outputAbsDir).Path

$stagingRoot = Join-Path $outputAbsDir "_staging_$Runtime"
$publishDir = Join-Path $stagingRoot 'publish'
$packageDir = Join-Path $stagingRoot 'package'

# 再実行時に古い成果物が混入しないようステージング領域を初期化する
if (Test-Path -LiteralPath $stagingRoot) {
    Remove-Item -LiteralPath $stagingRoot -Recurse -Force
}

try {
    New-Item -ItemType Directory -Path $publishDir -Force | Out-Null
    New-Item -ItemType Directory -Path $packageDir -Force | Out-Null

    Write-Output "Publishing StarryDesktop v$cleanVersion ($Runtime)..."
    & dotnet publish $projectPath `
        -c Release `
        -r $Runtime `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -p:Version=$cleanVersion `
        -o $publishDir

    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE."
    }

    $publishedExe = Join-Path $publishDir 'StarryDesktop.exe'
    if (-not (Test-Path -LiteralPath $publishedExe)) {
        throw "Published executable not found: $publishedExe"
    }

    # 配布パッケージに含めるファイルをステージングフォルダへ集約する
    Copy-Item -LiteralPath $publishedExe -Destination (Join-Path $packageDir 'StarryDesktop.exe') -Force
    foreach ($docName in @('LICENSE', 'THIRD_PARTY_NOTICES.md', 'README.md')) {
        $docPath = Join-Path $repoRoot $docName
        if (-not (Test-Path -LiteralPath $docPath)) {
            throw "Required distribution file not found: $docPath"
        }
        Copy-Item -LiteralPath $docPath -Destination (Join-Path $packageDir $docName) -Force
    }

    $zipFileName = "StarryDesktop-v$cleanVersion-$Runtime.zip"
    $zipPath = Join-Path $outputAbsDir $zipFileName
    if (Test-Path -LiteralPath $zipPath) {
        Remove-Item -LiteralPath $zipPath -Force
    }

    Write-Output "Creating archive: $zipPath"
    Compress-Archive -Path (Join-Path $packageDir '*') -DestinationPath $zipPath -Force

    $hashResult = Get-FileHash -LiteralPath $zipPath -Algorithm SHA256
    $sha256Lower = $hashResult.Hash.ToLowerInvariant()
    $shaFilePath = Join-Path $outputAbsDir 'SHA256SUMS.txt'

    # Linux/macOS/Windows 互換のため LF 改行かつ BOM なし UTF-8 で書き出す
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($shaFilePath, "$sha256Lower  $zipFileName`n", $utf8NoBom)

    $zipSizeMb = [Math]::Round(((Get-Item -LiteralPath $zipPath).Length / 1MB), 2)
    Write-Output "Package created successfully."
    Write-Output "  ZIP   : $zipPath ($zipSizeMb MB)"
    Write-Output "  SHA256: $sha256Lower"
    Write-Output "  SUMS  : $shaFilePath"
}
finally {
    # 成否にかかわらず一時ステージングディレクトリをクリーンアップする
    if (Test-Path -LiteralPath $stagingRoot) {
        Remove-Item -LiteralPath $stagingRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
