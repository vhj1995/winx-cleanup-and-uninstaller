<p align="center">
  <img src="WinXCleanup/Assets/AppIcon.png" alt="WinX Cleanup Free Icon" width="96" height="96" />
</p>

<h1 align="center">WinX Cleanup Free</h1>
<p align="center">
  <strong>Lightweight Windows Disk Cleaner &amp; Deep App Uninstaller</strong><br />
  Built with C# (.NET 8) + WinUI 3 (Windows App SDK) + iOS Liquid Glass design
</p>

<p align="center">
  <img src="https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square" alt=".NET 8" />
  <img src="https://img.shields.io/badge/UI-WinUI%203-0078D4?style=flat-square" alt="WinUI 3" />
  <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-00A4EF?style=flat-square" alt="Windows 10/11 x64" />
  <img src="https://img.shields.io/badge/License-MIT-28A745?style=flat-square" alt="MIT License" />
  <img src="https://img.shields.io/badge/Services-Zero%20Background-6C757D?style=flat-square" alt="Zero Background Services" />
</p>

---

## Overview

**WinX Cleanup Free** is a fast, portable, single-executable Windows utility that combines safe storage cleaning with a Revo-style desktop app uninstaller and leftover scanner—with **zero background services**, **zero telemetry**, and a clean **iOS Liquid Glass + Windows 11 Mica/Acrylic** interface supporting adaptive Light and Dark modes.

## Screenshots

| Disk Cleaner (Liquid Glass Dark) | Disk Cleaner (Liquid Glass Light) |
| :---: | :---: |
| ![Disk Cleaner - Liquid Glass Dark](docs/screenshots/disk-cleaner-dark.png) | ![Disk Cleaner - Liquid Glass Light](docs/screenshots/disk-cleaner-light.png) |

| App Uninstaller (Liquid Glass Dark) | Disk Cleaner (Modern Fluent Dark) |
| :---: | :---: |
| ![App Uninstaller - Liquid Glass Dark](docs/screenshots/app-uninstaller-dark.png) | ![Disk Cleaner - Modern Fluent Dark](docs/screenshots/modern-fluent-dark.png) |

## Features

### Disk Cleaner
- **Live Drive `C:` Telemetry:** Animated circular storage ring displaying total, used, free, and selected reclaimable space.
- **Dry-Run Read-Only Scanner First:** Async, cancellable multi-threaded scan calculates exact MB/GB and item counts before removing anything.
- **Safe Native Categories:**
  - User Temporary Files (`%TEMP%`)
  - System Temporary Files (`C:\Windows\Temp`)
  - Windows Update Cache (`C:\Windows\SoftwareDistribution\Download`) & Delivery Optimization
  - Recycle Bin (across all fixed drives via Win32 `SHQueryRecycleBin` / `SHEmptyRecycleBin`)
  - DirectX Shader Cache & Windows Thumbnail/Icon Cache (`thumbcache_*.db`, `iconcache_*.db`)
  - Windows Error Reporting & Crash Dumps (`WER`, `CrashDumps`, `Minidump`)
  - Major Browser Caches (**Chrome, Edge, Brave, Firefox** — *cache folders only*; cookies, passwords, and history are never touched)
  - Old Installers in Downloads (unchecked by default; `.exe`/`.msi` older than 30 days)
- **Live Cleanup Progress & Post-Cleanup Summary:** Tracks exact space freed, files deleted, locked/skipped files (with an expandable **View Skipped Log** drawer), and time taken.

### App Uninstaller & Leftover Scanner
- **Installed Win32 Apps Discovery:** Reads 64-bit and 32-bit `HKLM` and `HKCU` Uninstall keys with extracted native app icons, search, sort (Name, Size, Publisher, Install Date), and a **Hide system components** filter toggle.
- **Guided Native Uninstall:** Optional **Create System Restore Point first** checkbox (`SRSetRestorePoint`), executes official MSI (`MsiExec`), NSIS, Inno Setup, or EXE uninstallers, and waits for the full process tree to exit.
- **Checkbox-Controlled Leftover Scanner:** Scans with **Safe** or **Moderate** depth across original `InstallLocation`, `%APPDATA%`, `%LOCALAPPDATA%`, `C:\ProgramData`, `Program Files`, orphaned Desktop/Start Menu shortcuts, and `HKCU`/`HKLM`/`WOW6432Node` `Software` keys—with confidence badges and Select All / Deselect All controls.
- **Automatic `.reg` Backups & Recycle Bin Safety:** Exports checked registry keys to a timestamped UTF-16 `.reg` file in `%LOCALAPPDATA%\DiskCleaner\Backups\` before deletion (aborts registry deletion if backup fails) and moves leftover files/folders to the Recycle Bin by default via `SHFileOperation` (`FOF_ALLOWUNDO`) with a toggle for permanent delete.

## Safety Model

- **Hard-coded Blocklist (`SafetyGuard`):** Never scans, lists, or deletes OS-critical roots (`C:\Windows`, `Program Files` root, `AppData` root, `HKLM\SOFTWARE\Microsoft`, etc.) or shared vendor folders still containing other installed applications.
- **Browser Data Protection:** Strictly targets cache directories only; never touches cookies, logins, bookmarks, extensions, or browsing history.
- **Administrator Privileges:** Manifest is set to `requireAdministrator` so system caches, Restore Points, `HKLM` entries, and `Program Files` leftovers work directly on launch.
- **Graceful Locked-File Handling:** Active/in-use files are skipped cleanly and recorded in the post-cleanup log.

## Requirements

- Windows 10 (1809+) or Windows 11 (x64)
- **To run the portable release:** No extra runtime required (self-contained `.NET 8` + Windows App SDK single executable)
- **To build from source:** .NET 8 SDK (or newer SDK targeting `net8.0-windows10.0.19041.0`)

## Build & Publish

### Debug Build
```powershell
dotnet build .\WinXCleanup\WinXCleanup.csproj -c Debug -p:Platform=x64
```

### Single-File Portable Release
```powershell
dotnet publish .\WinXCleanup\WinXCleanup.csproj -c Release -p:PublishProfile=win-x64-release -p:Platform=x64
```
Output executable:
```text
WinXCleanup\bin\Release\net8.0-windows10.0.19041.0\win-x64\publish\WinXCleanupFree.exe
```

### Automated GitHub Builds & Releases
A GitHub Actions workflow ([`.github/workflows/release.yml`](.github/workflows/release.yml)) automatically builds the portable `win-x64` executable:
- **Every push to `main` & pull request:** builds and uploads `WinXCleanup-win-x64-portable` (executable + `.sha256` checksum) as a downloadable Actions artifact.
- **Version tags (`v*`):** builds and publishes a downloadable GitHub Release with `WinXCleanup-win-x64-portable.exe`, `WinXCleanup-win-x64-portable.exe.sha256`, and auto-generated release notes:
  ```powershell
  git tag v1.1.0
  git push origin v1.1.0
  ```
- **Manual run:** trigger **Build & Publish Portable Release** from the GitHub **Actions** tab (optionally provide `tag_name` to publish a GitHub Release).

## Code Signing

See [CODE_SIGNING.md](CODE_SIGNING.md) for local self-signed dev certificate generation (`scripts/generate-dev-cert.ps1`), signing (`scripts/sign.ps1`), and free publicly trusted open-source signing via **SignPath Foundation** for GitHub releases.

> **Security:** Never commit private certificates (`*.pfx`, `certs/private/`) to version control. They are ignored via `.gitignore`.

## Project Structure

```text
win-clean/
├── WinXCleanup.sln
├── LICENSE
├── README.md
├── CODE_SIGNING.md
├── scripts/
│   ├── generate-dev-cert.ps1
│   └── sign.ps1
└── WinXCleanup/
    ├── Assets/              # AppIcon.png & multi-size AppIcon.ico
    ├── Controls/            # StorageRingControl
    ├── Converters/          # Value converters
    ├── Helpers/             # NativeMethods, SafetyGuard, ProcessHelper, ByteFormatter
    ├── Models/              # Cleaner, Telemetry, and Uninstaller models
    ├── Properties/          # win-x64-release.pubxml single-file profile
    ├── Services/            # Scanner, Cleaner, AppDiscovery, Uninstaller, Leftover services
    ├── Themes/              # LiquidGlassTheme.xaml (Light & Dark)
    ├── ViewModels/          # Main, DiskCleaner, AppUninstaller ViewModels
    └── Views/               # DiskCleanerView & AppUninstallerView
```

## License

Licensed under the [MIT License](LICENSE).
