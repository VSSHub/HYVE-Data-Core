param(
    [string]$Version = "1.0.0",
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"

$root = Resolve-Path (Join-Path $PSScriptRoot "..")
$releaseRoot = Join-Path $root "releases"
$releaseName = "HYVE-Data-Core-v$Version-$Runtime"
$releasePath = Join-Path $releaseRoot $releaseName
$desktopOut = Join-Path $releasePath "Desktop"
$cliOut = Join-Path $releasePath "CLI"
$docsOut = Join-Path $releasePath "docs"
$assetsOut = Join-Path $releasePath "assets"

if (Test-Path $releasePath) {
    Remove-Item -LiteralPath $releasePath -Recurse -Force
}

New-Item -ItemType Directory -Force -Path $desktopOut, $cliOut, $docsOut, $assetsOut | Out-Null

Push-Location $root
try {
    dotnet publish ".\Hyve.DataCore.Desktop\Hyve.DataCore.Desktop.csproj" `
        -c Release `
        -r $Runtime `
        --self-contained true `
        -p:PublishSingleFile=false `
        -o $desktopOut

    dotnet publish ".\Hyve.DataCore.Cli\Hyve.DataCore.Cli.csproj" `
        -c Release `
        -r $Runtime `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -o $cliOut

    Copy-Item -LiteralPath ".\README.md" -Destination (Join-Path $releasePath "README.md") -Force
    Copy-Item -LiteralPath ".\LICENSE" -Destination (Join-Path $releasePath "LICENSE") -Force
    Copy-Item -LiteralPath ".\NOTICE" -Destination (Join-Path $releasePath "NOTICE") -Force
    Copy-Item -LiteralPath ".\THIRD-PARTY-NOTICES.md" -Destination (Join-Path $releasePath "THIRD-PARTY-NOTICES.md") -Force

    Copy-Item -Path ".\docs\*.md" -Destination $docsOut -Force
    $publicDocsOut = Join-Path $docsOut "public"
    New-Item -ItemType Directory -Force -Path $publicDocsOut | Out-Null
    Copy-Item -Path ".\docs\public\*.pdf", ".\docs\public\*.docx" -Destination $publicDocsOut -Force

    Copy-Item -LiteralPath ".\assets\branding" -Destination $assetsOut -Recurse -Force

    @"
@echo off
pushd "%~dp0Desktop"
start "" "HYVE Data Core.exe"
popd
"@ | Set-Content -Path (Join-Path $releasePath "Launch-HYVE-Data-Core.cmd") -Encoding ASCII

    @"
@echo off
"%~dp0CLI\hyvedatacore.exe" %*
"@ | Set-Content -Path (Join-Path $releasePath "hyvedatacore.cmd") -Encoding ASCII

    $checksums = Get-ChildItem -LiteralPath $releasePath -Recurse -File |
        Where-Object { $_.Name -ne "SHA256SUMS.txt" } |
        Sort-Object FullName |
        ForEach-Object {
            $relative = $_.FullName.Substring($releasePath.Length + 1).Replace("\", "/")
            $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
            "$hash  $relative"
        }

    $checksums | Set-Content -Path (Join-Path $releasePath "SHA256SUMS.txt") -Encoding ASCII

    $zipPath = Join-Path $releaseRoot "$releaseName.zip"
    if (Test-Path $zipPath) {
        Remove-Item -LiteralPath $zipPath -Force
    }

    Compress-Archive -LiteralPath $releasePath -DestinationPath $zipPath -Force
    $zipHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    "$zipHash  $(Split-Path -Leaf $zipPath)" | Set-Content -Path "$zipPath.sha256" -Encoding ASCII

    Write-Host "Release folder: $releasePath"
    Write-Host "Release zip:    $zipPath"
}
finally {
    Pop-Location
}
