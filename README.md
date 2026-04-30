# HYVE Data Core

Pattern-Based Encrypted Storage That Verifies, Protects, and Recovers Your Data.

HYVE Data Core is a software-first storage engine and desktop app. It turns files into compressed, encrypted, chunked, integrity-checked `.hyvedata` archives with Reed-Solomon recovery shards and PSO pattern metadata.

Created by Anthony S. Owens with VibeSoftware Solutions in Wilson, NC.

Public contact: mAJIXX@VIBESOFTWARESOLUTIONS.COM

## What It Does

```text
Store smarter
Verify constantly
Repair automatically
Restore perfectly
```

HYVE is not infinite storage. It is resilient encrypted storage with a clear recovery model.

## Current Version

```text
Archive format: 1.0
Runtime: .NET 8
Desktop UI: Avalonia
Compression: Brotli
Encryption: AES-256-GCM
Key derivation: PBKDF2-SHA256 or Argon2id
Recovery: Reed-Solomon GF(256)
Integrity: SHA-256 + signed manifests
```

## Completed v1.0 Feature Set

The consumer installer now represents the completed roadmap feature set:

```text
v0.5 Progress reporting and operation cancellation
v0.6 Parallel chunk encryption and recovery generation
v0.7 Code signing and MSIX packaging tooling
v0.8 Keyfile and Argon2id support
v0.9 Signed manifests
v1.0 Consumer release packaging
```

## Projects

```text
Hyve.DataCore          Engine library
Hyve.DataCore.Cli      Command line tool
Hyve.DataCore.Desktop  Avalonia desktop app
Hyve.DataCore.Tests    Test suite
```

## Run From Source

Build and test:

```powershell
dotnet build HyveDataCore.slnx
dotnet test HyveDataCore.slnx
```

Launch the desktop app:

```powershell
dotnet run --project Hyve.DataCore.Desktop
```

Use the CLI:

```powershell
dotnet run --project Hyve.DataCore.Cli -- create --name "My Data Core" --out "./mydata.hyvedata" --password "test-password" --recovery standard
dotnet run --project Hyve.DataCore.Cli -- create --name "Secure Core" --out "./secure.hyvedata" --password "test-password" --recovery strong --kdf argon2id --keyfile "./hyve.key" --progress
dotnet run --project Hyve.DataCore.Cli -- add --core "./mydata.hyvedata" --path "./files" --password "test-password"
dotnet run --project Hyve.DataCore.Cli -- verify --core "./mydata.hyvedata" --password "test-password"
dotnet run --project Hyve.DataCore.Cli -- doctor --core "./mydata.hyvedata" --password "test-password"
dotnet run --project Hyve.DataCore.Cli -- restore --core "./mydata.hyvedata" --out "./restore" --password "test-password"
```

Safer password input:

```powershell
echo test-password | dotnet run --project Hyve.DataCore.Cli -- verify --core "./mydata.hyvedata" --password-stdin
$env:HYVE_PASSWORD="test-password"
dotnet run --project Hyve.DataCore.Cli -- verify --core "./mydata.hyvedata" --password-env HYVE_PASSWORD
```

## Recovery Policies

```text
standard = 4 data + 2 parity
strong   = 6 data + 3 parity
max      = 8 data + 4 parity
```

Use stronger profiles when repair capacity matters more than storage overhead.

## Desktop App

The desktop dashboard supports:

```text
Create Core
Open Core
Add Files
Add Folder
Verify
Doctor
Restore
Export Report
Tutorial
File list
Archive health
Recovery shard health
PSO entropy bars
Progress reporting
Cancellation
PBKDF2 / Argon2id selection
Keyfile selection
```

## Package A Release

From the repository root:

```powershell
.\tools\Publish-Release.ps1
```

Output:

```text
releases/HYVE-Data-Core-v1.0.0-win-x64/
releases/HYVE-Data-Core-v1.0.0-win-x64.zip
```

## Build Windows Installer

Inno Setup 6 is required for the installer build.

```powershell
.\tools\Build-Installer.ps1
```

Output:

```text
releases/installer/HYVE-Data-Core-Setup-v1.0.0-win-x64.exe
releases/installer/HYVE-Data-Core-Setup-v1.0.0-win-x64.exe.sha256
```

## Build MSIX

Windows SDK is required for `makeappx.exe`.

```powershell
.\tools\Build-MSIX.ps1
```

Output:

```text
releases/msix/HYVE-Data-Core-v1.0.0-win-x64.msix
releases/msix/HYVE-Data-Core-v1.0.0-win-x64.msix.sha256
```

## Sign A Release

Use a real code-signing certificate before public distribution:

```powershell
.\tools\Sign-Release.ps1 -CertificateSubject "VibeSoftware Solutions"
```

Or sign with a PFX:

```powershell
.\tools\Sign-Release.ps1 -PfxPath ".\certs\publisher.pfx" -PfxPassword "..."
```

## Build Consumer Release

```powershell
.\tools\Build-Consumer-Release.ps1
```

The release includes:

```text
Desktop app
CLI executable
Docs
Brand assets
LICENSE
THIRD-PARTY-NOTICES.md
SHA256SUMS.txt
Launch-HYVE-Data-Core.cmd
hyvedatacore.cmd
```

## Documentation

```text
docs/HYVEDATA_FORMAT.md  Archive format
docs/DESKTOP_APP.md      Desktop app notes
docs/BRAND.md            Logo and color usage
```

## Security Notes

HYVE uses authenticated encryption per chunk and verifies restored files against the original SHA-256 hash. Version 1.0 supports PBKDF2-SHA256, Argon2id, optional keyfiles, Reed-Solomon repair, and HMAC-SHA256 signed archive manifests. Public installer trust still requires a real code-signing certificate.

## Publisher

```text
Creator: Anthony S. Owens
Company: VibeSoftware Solutions
Location: Wilson, NC
Email: mAJIXX@VIBESOFTWARESOLUTIONS.COM
Product: HYVE Data Core
```

## License

HYVE Data Core is source-available proprietary software under the HYVE Data
Core Software License. Public access to this repository does not make the
project open source, public domain, Apache-licensed, MIT-licensed, GPL-licensed,
or free for commercial reuse.

You may download, install, run, and evaluate HYVE Data Core, but commercial
redistribution, rebranding, hosted service use, or reuse of the source code
requires written permission from VibeSoftware Solutions. See [LICENSE](LICENSE)
and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Release Status

```text
v0.5 Progress reporting and operation cancellation: implemented
v0.6 Parallel chunk encryption and recovery generation: implemented
v0.7 Code signing and MSIX packaging: tooling implemented
v0.8 Keyfile and Argon2id support: implemented
v0.9 Signed manifests: implemented
v1.0 Consumer release: build pipeline implemented
```
