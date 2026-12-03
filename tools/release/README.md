# DeskMate Windows Release Pipeline

This directory contains DeskMate's reproducible Windows release packaging scripts, per-user Inno Setup installer script, and `update.json` manifest generator aligned with `RemoteUpdateCheckService`.

## Contents

- `Publish-DeskMate.ps1`: Validates root `VERSION` (`MAJOR.MINOR.PATCH`), verifies NuGet lockfiles (`--locked-mode`), runs Release tests, publishes self-contained `DeskMate.App` outputs (`win-x64` / `win-arm64`) with checks for zero `.pdb` files, `DeskMate.Providers.*.dll` assemblies, and staged `providers/` output, packages portable `.zip` archives (and optional Inno Setup `.exe` installers via `-PackageInstaller`), writes `SHA256SUMS.txt`, and emits `update.json`.
- `New-UpdateManifest.ps1`: Generates `update.json` (`schemaVersion: 1`) matching `DeskMate.Application.Updates.RemoteUpdateCheckService` (`assets.x64` / `assets.arm64` URLs and SHA-256 digests).
- `installer/DeskMate.iss` & `installer/Build-Installer.ps1`: Per-user Inno Setup 6 installer (`%LocalAppData%\Programs\DeskMate`, `PrivilegesRequired=lowest` with zero UAC elevation, Start Menu shortcut, optional Desktop and sign-in launch tasks, bundled `TERMS.md`, `LICENSE`, and third-party notices, plus clean Add/Remove Programs uninstall).

## Local Dry-Run Example

```powershell
# Portable zip + SHA256SUMS.txt + dry-run update.json (x64, skipping already-verified tests if desired)
powershell -NoProfile -ExecutionPolicy Bypass -File tools/release/Publish-DeskMate.ps1 -Runtime win-x64

# Include per-user Inno Setup .exe installer (requires Inno Setup 6 ISCC.exe installed)
powershell -NoProfile -ExecutionPolicy Bypass -File tools/release/Publish-DeskMate.ps1 -Runtime win-x64 -PackageInstaller
```

Outputs are written to `artifacts/release/v<VERSION>/packages/` (gitignored; delete `artifacts/` after local verification if keeping a clean temporary workspace).

## Trust Pinning Before Public Release (Milestone 8B)

Live endpoints, ECDSA P-256 registry signing keys, and Authenticode publisher certificate thumbprints live exclusively in [`src/DeskMate.App/ReleaseTrustConfiguration.cs`](../../src/DeskMate.App/ReleaseTrustConfiguration.cs). Placeholder `https://example.com/` endpoints and empty key/thumbprint sets fail closed until live cutover.
