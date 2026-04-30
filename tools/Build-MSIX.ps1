param(
    [string]$Version = "1.0.0",
    [string]$Runtime = "win-x64",
    [string]$Publisher = "CN=VibeSoftware Solutions",
    [string]$MakeAppx = ""
)

$ErrorActionPreference = "Stop"

$root = Resolve-Path (Join-Path $PSScriptRoot "..")
$releaseRoot = Join-Path $root "releases"
$releaseName = "HYVE-Data-Core-v$Version-$Runtime"
$releasePath = Join-Path $releaseRoot $releaseName
$msixRoot = Join-Path $releaseRoot "msix"
$layoutPath = Join-Path $msixRoot "layout"
$packagePath = Join-Path $msixRoot "$releaseName.msix"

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

function Convert-Version([string]$Value) {
    $parts = $Value.Split(".")
    while ($parts.Count -lt 4) {
        $parts += "0"
    }

    return ($parts[0..3] -join ".")
}

function New-LogoAsset([string]$Source, [string]$Destination, [int]$Size) {
    Add-Type -AssemblyName System.Drawing
    $image = [System.Drawing.Image]::FromFile($Source)
    try {
        $bitmap = New-Object System.Drawing.Bitmap $Size, $Size
        try {
            $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
            try {
                $graphics.Clear([System.Drawing.Color]::Transparent)
                $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $graphics.DrawImage($image, 0, 0, $Size, $Size)
            }
            finally {
                $graphics.Dispose()
            }

            $bitmap.Save($Destination, [System.Drawing.Imaging.ImageFormat]::Png)
        }
        finally {
            $bitmap.Dispose()
        }
    }
    finally {
        $image.Dispose()
    }
}

if ([string]::IsNullOrWhiteSpace($MakeAppx)) {
    $MakeAppx = Find-Tool "makeappx.exe"
}

if ([string]::IsNullOrWhiteSpace($MakeAppx) -or -not (Test-Path -LiteralPath $MakeAppx)) {
    throw "makeappx.exe not found. Install the Windows SDK or pass -MakeAppx."
}

if (-not (Test-Path -LiteralPath $releasePath)) {
    & (Join-Path $PSScriptRoot "Publish-Release.ps1") -Version $Version -Runtime $Runtime
}

if (Test-Path -LiteralPath $layoutPath) {
    Remove-Item -LiteralPath $layoutPath -Recurse -Force
}

New-Item -ItemType Directory -Force -Path $layoutPath, (Join-Path $layoutPath "Assets") | Out-Null
Copy-Item -Path (Join-Path $releasePath "*") -Destination $layoutPath -Recurse -Force

$sourceLogo = Join-Path $root "assets\branding\hyve-data-core-icon.png"
New-LogoAsset $sourceLogo (Join-Path $layoutPath "Assets\StoreLogo.png") 50
New-LogoAsset $sourceLogo (Join-Path $layoutPath "Assets\Square44x44Logo.png") 44
New-LogoAsset $sourceLogo (Join-Path $layoutPath "Assets\Square150x150Logo.png") 150

$packageVersion = Convert-Version $Version
$manifest = @"
<?xml version="1.0" encoding="utf-8"?>
<Package
  xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
  xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
  xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities"
  IgnorableNamespaces="uap rescap">
  <Identity Name="HYVE.DataCore" Publisher="$Publisher" Version="$packageVersion" ProcessorArchitecture="x64" />
  <Properties>
    <DisplayName>HYVE Data Core</DisplayName>
    <PublisherDisplayName>VibeSoftware Solutions</PublisherDisplayName>
    <Logo>Assets\StoreLogo.png</Logo>
  </Properties>
  <Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.17763.0" MaxVersionTested="10.0.26100.0" />
  </Dependencies>
  <Resources>
    <Resource Language="en-us" />
  </Resources>
  <Applications>
    <Application Id="HYVEDataCore" Executable="Desktop\HYVE Data Core.exe" EntryPoint="Windows.FullTrustApplication">
      <uap:VisualElements
        DisplayName="HYVE Data Core"
        Description="Pattern-based encrypted storage by Anthony S. Owens with VibeSoftware Solutions from Wilson, NC. Contact: mAJIXX@VIBESOFTWARESOLUTIONS.COM"
        BackgroundColor="#102029"
        Square44x44Logo="Assets\Square44x44Logo.png"
        Square150x150Logo="Assets\Square150x150Logo.png" />
    </Application>
  </Applications>
  <Capabilities>
    <rescap:Capability Name="runFullTrust" />
  </Capabilities>
</Package>
"@

$manifest | Set-Content -Path (Join-Path $layoutPath "AppxManifest.xml") -Encoding UTF8

New-Item -ItemType Directory -Force -Path $msixRoot | Out-Null
if (Test-Path -LiteralPath $packagePath) {
    Remove-Item -LiteralPath $packagePath -Force
}

& $MakeAppx pack /d $layoutPath /p $packagePath /o
if ($LASTEXITCODE -ne 0) {
    throw "makeappx failed with exit code $LASTEXITCODE."
}

$hash = (Get-FileHash -LiteralPath $packagePath -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $(Split-Path -Leaf $packagePath)" | Set-Content -Path "$packagePath.sha256" -Encoding ASCII

Write-Host "MSIX package: $packagePath"
Write-Host "SHA-256:      $hash"
