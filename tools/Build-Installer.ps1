param(
    [string]$Version = "1.0.0",
    [string]$Runtime = "win-x64",
    [string]$InnoCompiler = ""
)

$ErrorActionPreference = "Stop"

$root = Resolve-Path (Join-Path $PSScriptRoot "..")
$releaseRoot = Join-Path $root "releases"
$installerRoot = Join-Path $releaseRoot "installer"
$releaseName = "HYVE-Data-Core-v$Version-$Runtime"
$setupName = "HYVE-Data-Core-Setup-v$Version-$Runtime.exe"
$setupPath = Join-Path $installerRoot $setupName
$scriptPath = Join-Path $root "installer\HYVEDataCore.iss"

if ([string]::IsNullOrWhiteSpace($InnoCompiler)) {
    $candidates = @(
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe"
    )

    $InnoCompiler = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}

if ([string]::IsNullOrWhiteSpace($InnoCompiler) -or -not (Test-Path -LiteralPath $InnoCompiler)) {
    throw "Inno Setup compiler not found. Install Inno Setup 6 or pass -InnoCompiler."
}

Push-Location $root
try {
    & (Join-Path $PSScriptRoot "Publish-Release.ps1") -Version $Version -Runtime $Runtime

    New-Item -ItemType Directory -Force -Path $installerRoot | Out-Null

    if (Test-Path -LiteralPath $setupPath) {
        Remove-Item -LiteralPath $setupPath -Force
    }

    & $InnoCompiler `
        "/DMyAppVersion=$Version" `
        "/DMyRuntime=$Runtime" `
        $scriptPath

    if ($LASTEXITCODE -ne 0) {
        throw "Inno Setup compiler failed with exit code $LASTEXITCODE."
    }

    if (-not (Test-Path -LiteralPath $setupPath)) {
        throw "Installer was not created: $setupPath"
    }

    $hash = (Get-FileHash -LiteralPath $setupPath -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $setupName" | Set-Content -Path "$setupPath.sha256" -Encoding ASCII

    Write-Host "Release folder: $releaseRoot\$releaseName"
    Write-Host "Installer:      $setupPath"
    Write-Host "SHA-256:        $hash"
}
finally {
    Pop-Location
}
