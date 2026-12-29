# GenshinOverlay&Launcher

Lightweight .NET 10 WPF system-tray launcher, click-through party HUD timer overlay, and optional native macro engine for Genshin Impact on Windows.

## Requirements

- Windows 10/11 (x64)
- [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) (release builds are framework-dependent single-file executables)

## Release Artifacts

Prebuilt binaries are published via GitHub Actions on release tags (`v*` or `genshin-overlay-v*`):

- `GenshinOverlayLauncher.exe` — framework-dependent single-file executable
- `GenshinOverlayLauncher.zip` — zipped copy of the executable
- `SHA256SUMS.txt` — SHA-256 checksums for verification

## Windows Integration & Uninstall

- On startup, the app registers and auto-heals `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\KerkenezGaming-genshin-overlay` (for Windows Installed Apps and Kerkenez Installer compatibility), any existing Startup `Run` entry, and any existing Start Menu/Desktop shortcuts pointing to a moved executable. It also migrates legacy `Uninstall\KerkenezGaming` keys, `Run\KerkenezGaming` values, and `Kerkenez Gaming.lnk` shortcuts owned by `GenshinOverlayLauncher.exe`.
- Optional **Add Start Menu Shortcut** (`%APPDATA%\Microsoft\Windows\Start Menu\Programs\Kerkenez\Genshin Overlay & Launcher.lnk`) and **Add Desktop Shortcut** buttons are available in **Settings**.
- Run `GenshinOverlayLauncher.exe --uninstall` (add `--quiet` for silent mode) to stop any running instance and remove Windows registry entries and shortcuts while preserving `%APPDATA%\Kerkenez\GenshinOverlay` and the executable.

## Local Development

```powershell
# Build the solution
dotnet build GenshinOverlayLauncher.slnx -c Release

# Run automated tests
dotnet test GenshinOverlayLauncher.slnx -c Release --no-build
```

## CI Integration

This project implements the drop-in monorepo build contract documented in [`../BUILD_CONTRACT.md`](../BUILD_CONTRACT.md):

- `kerkenez.project.json` — project ID (`genshin-overlay`), runner (`windows-latest`), and `.NET 10.0.x` toolchain declaration.
- `build.ps1` — builds, runs tests, and publishes `GenshinOverlayLauncher.exe` and `GenshinOverlayLauncher.zip` to the output directory.
