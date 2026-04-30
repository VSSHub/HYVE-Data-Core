param(
    [string]$Version = "1.0.0",
    [string]$Runtime = "win-x64",
    [string]$Publisher = "CN=VibeSoftware Solutions"
)

$ErrorActionPreference = "Stop"

$root = Resolve-Path (Join-Path $PSScriptRoot "..")
Push-Location $root
try {
    dotnet build ".\HyveDataCore.slnx"
    dotnet test ".\HyveDataCore.slnx"
    & ".\tools\Build-Installer.ps1" -Version $Version -Runtime $Runtime
    & ".\tools\Build-MSIX.ps1" -Version $Version -Runtime $Runtime -Publisher $Publisher

    Write-Host "Consumer release artifacts are under:"
    Write-Host "  releases\HYVE-Data-Core-v$Version-$Runtime.zip"
    Write-Host "  releases\installer\HYVE-Data-Core-Setup-v$Version-$Runtime.exe"
    Write-Host "  releases\msix\HYVE-Data-Core-v$Version-$Runtime.msix"
    Write-Host "Run tools\Sign-Release.ps1 with your code-signing certificate before public distribution."
}
finally {
    Pop-Location
}
