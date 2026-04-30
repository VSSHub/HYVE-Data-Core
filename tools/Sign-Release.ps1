param(
    [string]$Version = "1.0.0",
    [string]$Runtime = "win-x64",
    [string]$SignTool = "",
    [string]$CertificateThumbprint = "",
    [string]$CertificateSubject = "",
    [string]$PfxPath = "",
    [string]$PfxPassword = "",
    [string]$TimestampServer = "http://timestamp.digicert.com"
)

$ErrorActionPreference = "Stop"

$root = Resolve-Path (Join-Path $PSScriptRoot "..")
$releaseRoot = Join-Path $root "releases"
$releaseName = "HYVE-Data-Core-v$Version-$Runtime"
$releasePath = Join-Path $releaseRoot $releaseName
$installerPath = Join-Path $releaseRoot "installer\HYVE-Data-Core-Setup-v$Version-$Runtime.exe"
$msixPath = Join-Path $releaseRoot "msix\$releaseName.msix"

function Find-Tool([string]$Name) {
    $roots = @(
        "C:\Program Files (x86)\Windows Kits\10\bin",
        "C:\Program Files\Windows Kits\10\bin"
    ) | Where-Object { Test-Path -LiteralPath $_ }

    $tool = foreach ($candidateRoot in $roots) {
        Get-ChildItem -Path $candidateRoot -Recurse -Filter $Name -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match "\\x64\\$Name$" } |
            Sort-Object FullName -Descending |
            Select-Object -First 1
    }

    return $tool.FullName | Select-Object -First 1
}

if ([string]::IsNullOrWhiteSpace($SignTool)) {
    $SignTool = Find-Tool "signtool.exe"
}

if ([string]::IsNullOrWhiteSpace($SignTool) -or -not (Test-Path -LiteralPath $SignTool)) {
    throw "signtool.exe not found. Install the Windows SDK or pass -SignTool."
}

$artifacts = @(
    (Join-Path $releasePath "Desktop\HYVE Data Core.exe"),
    (Join-Path $releasePath "CLI\hyvedatacore.exe"),
    $installerPath,
    $msixPath
) | Where-Object { Test-Path -LiteralPath $_ }

if ($artifacts.Count -eq 0) {
    throw "No signable artifacts found. Build the release first."
}

foreach ($artifact in $artifacts) {
    $args = @("sign", "/fd", "SHA256", "/tr", $TimestampServer, "/td", "SHA256")

    if (-not [string]::IsNullOrWhiteSpace($PfxPath)) {
        $args += @("/f", $PfxPath)
        if (-not [string]::IsNullOrWhiteSpace($PfxPassword)) {
            $args += @("/p", $PfxPassword)
        }
    }
    elseif (-not [string]::IsNullOrWhiteSpace($CertificateThumbprint)) {
        $args += @("/sha1", $CertificateThumbprint)
    }
    elseif (-not [string]::IsNullOrWhiteSpace($CertificateSubject)) {
        $args += @("/n", $CertificateSubject)
    }
    else {
        throw "Provide -PfxPath, -CertificateThumbprint, or -CertificateSubject for code signing."
    }

    $args += $artifact
    & $SignTool @args
    if ($LASTEXITCODE -ne 0) {
        throw "signtool failed for $artifact with exit code $LASTEXITCODE."
    }
}

foreach ($artifact in $artifacts) {
    Get-AuthenticodeSignature -FilePath $artifact |
        Select-Object Path, Status, StatusMessage, SignerCertificate |
        Format-List
}
