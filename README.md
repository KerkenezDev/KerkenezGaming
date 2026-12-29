# KerkenezGaming

Monorepo for Kerkenez gaming utilities on Windows.

## Projects

- [`GenshinOverlay&Launcher`](./GenshinOverlay&Launcher) — Lightweight .NET 10 WPF system-tray launcher, click-through party HUD timer overlay, and optional native macro engine for Genshin Impact.

## CI & Releases

Every push or pull request to `main` automatically discovers and builds all enabled sub-projects using [`.github/workflows/ci-release.yml`](./.github/workflows/ci-release.yml).

- **Monorepo release**: push a tag like `v1.0.2` to build all sub-projects and publish a combined GitHub Release with `SHA256SUMS.txt`.
- **Single-project release (recommended)**: push a tag like `<project-id>-v<semver>` (e.g. `genshin-overlay-v1.1.0`) to build and release only that sub-project.
- **Auto-generated catalog**: [`gaming-catalog.json`](./gaming-catalog.json) is generated from all `*/kerkenez.project.json` manifests via [`scripts/generate-gaming-catalog.py`](./scripts/generate-gaming-catalog.py) and synced automatically on push to `main`.

## Adding a New Sub-Project

Sub-projects can be written in any language and plugged in without modifying the parent folder or workflow files. See [`BUILD_CONTRACT.md`](./BUILD_CONTRACT.md) for the manifest schema, build script contract, and templates.
