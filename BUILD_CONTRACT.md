# Drop-In Sub-Project Build Contract

`KerkenezGaming` uses a single language-agnostic GitHub Actions workflow ([`.github/workflows/ci-release.yml`](./.github/workflows/ci-release.yml)). To add a new sub-project in **any language**, drop a new folder at the monorepo root with:

1. `kerkenez.project.json` — project metadata and optional toolchain declaration
2. A build script (`build.ps1` on Windows, `build.sh` on Linux/macOS, or whatever path you declare in `build`)

You **never** need to edit the parent folder or `.github/workflows/ci-release.yml`.

```text
KerkenezGaming/
├── .github/workflows/ci-release.yml
├── BUILD_CONTRACT.md
├── README.md
├── GenshinOverlay&Launcher/
│   ├── kerkenez.project.json
│   └── build.ps1
└── <YourNewProject>/
    ├── kerkenez.project.json
    └── build.ps1  (or build.sh)
```

---

## Manifest Schema: `kerkenez.project.json`

| Field | Type | Required | Default | Description |
| :--- | :--- | :---: | :--- | :--- |
| `id` | string | **Yes** | — | Unique lowercase identifier matching `^[a-z0-9][a-z0-9-]*$`. Used for artifact naming and scoped release tags (`<id>-v<semver>`). |
| `name` | string | No | Directory name | Human-readable display name shown in GitHub Actions logs and job titles. |
| `runner` | string \| string[] | No | `"windows-latest"` | GitHub Actions runner label(s), e.g. `"windows-latest"`, `"ubuntu-latest"`, `"macos-latest"`, or `["windows-latest", "ubuntu-latest"]`. |
| `build` | string \| object | No | `"build.ps1"` (Windows) / `"build.sh"` (Unix) | Relative path to the build script inside the sub-project directory. May be an object `{ "windows": "build.ps1", "unix": "build.sh" }` for multi-runner projects. |
| `toolchains` | object | No | `{}` | Optional pre-installed toolchains (see table below). Omit or leave empty to install your own toolchain inside the build script. |
| `enabled` | boolean | No | `true` | Set to `false` to temporarily exclude the project from CI and releases. |

### Supported `toolchains` Keys

| Key | Setup Action / Mechanism | Example Value |
| :--- | :--- | :--- |
| `dotnet` | `actions/setup-dotnet@v4` | `"10.0.x"` |
| `node` | `actions/setup-node@v4` | `"22"` |
| `python` | `actions/setup-python@v5` | `"3.12"` |
| `go` | `actions/setup-go@v5` | `"1.24"` |
| `rust` | `rustup toolchain install` + `default` | `"stable"` |
| `java` | `actions/setup-java@v4` (Temurin) | `"21"` |

Need C++, Zig, Bun, Deno, or another tool? Leave `toolchains` empty (`{}`) and install/bootstrap it inside your build script.

---

## Build Script Contract

The CI workflow always runs your build script with the working directory set to your sub-project folder (`<MonorepoRoot>/<YourProject>/`).

### Environment Variables (All Platforms)

| Variable | Description | Example |
| :--- | :--- | :--- |
| `KERKENEZ_PROJECT_ID` | Manifest `id` | `genshin-overlay` |
| `KERKENEZ_PROJECT_NAME` | Manifest `name` | `Genshin Overlay & Launcher` |
| `KERKENEZ_PROJECT_DIR` | Folder name at monorepo root | `GenshinOverlay&Launcher` |
| `KERKENEZ_BUILD_SCRIPT` | Relative path to the script | `build.ps1` |
| `KERKENEZ_VERSION` | Version without leading `v` (or CI prerelease version) | `1.0.0` or `0.0.0-ci.a1b2c3d` |
| `KERKENEZ_TAG` | Git tag or branch name | `v1.0.0` or `main` |
| `KERKENEZ_MODE` | Build mode | `ci` or `release` |
| `KERKENEZ_OUT_DIR` | Absolute path where output artifacts MUST be written | `<repo>/_dist/<id>` |

### CLI Parameters (`.ps1` scripts)

When invoking a `.ps1` script, CI also passes these named parameters:

```powershell
-Version $env:KERKENEZ_VERSION -Tag $env:KERKENEZ_TAG -OutDir $outDir -Mode $env:KERKENEZ_MODE
```

### Requirements

1. **Exit code**: Exit `0` on success, non-zero on failure.
2. **Outputs**: Write one or more distributable files into `$OutDir` / `$KERKENEZ_OUT_DIR`. CI fails if the directory is empty.
3. **Unique filenames**: During a monorepo release (`v*`), assets from all sub-projects are flattened into one GitHub Release along with `SHA256SUMS.txt`. CI fails if two sub-projects produce the same filename — prefix your output filenames with your project name (e.g. `MyTool.exe`, `MyTool.zip`).
4. **Tests**: Run automated tests inside your build script before publishing artifacts.
5. **Version strings**: In `ci` mode, `KERKENEZ_VERSION` is `0.0.0-ci.<7-char-sha>`. If your compiler requires strictly numeric version fields (e.g. MSBuild `FileVersion`/`AssemblyVersion`), strip the suffix to `Major.Minor.Patch.0`.

> **Tip**: Folder names may contain special characters (such as `&`). Always use `-LiteralPath` in PowerShell and double-quote variables in Bash.

---

## Triggers & Release Tags

| Event | Behavior |
| :--- | :--- |
| Push / PR to `main` | **CI mode**: discovers and builds all enabled sub-projects, runs their tests, uploads workflow artifacts (`dist-<id>`), **no** GitHub Release created. |
| Push tag `v<semver>` (e.g. `v1.0.0`) | **Monorepo release**: builds all enabled sub-projects, generates `SHA256SUMS.txt`, and publishes a GitHub Release with all assets. |
| Push tag `<id>-v<semver>` (e.g. `genshin-overlay-v1.1.0`) | **Scoped release**: builds only the sub-project matching `<id>` and publishes a GitHub Release with its assets. |
| Manual `workflow_dispatch` | Leave `release_tag` empty for a CI build, or pass `v1.0.0` / `<id>-v1.0.0` to publish a release. |

Any release version containing `-`, `alpha`, `beta`, or `rc` is automatically marked as a GitHub **prerelease**.

---

## Copy-Paste Templates

### .NET (Windows Framework-Dependent Single-File)

`kerkenez.project.json`:
```json
{
  "id": "my-dotnet-tool",
  "name": "My .NET Tool",
  "runner": "windows-latest",
  "build": "build.ps1",
  "toolchains": {
    "dotnet": "10.0.x"
  }
}
```

`build.ps1`:
```powershell
param(
    [string]$Version = $(if ($env:KERKENEZ_VERSION) { $env:KERKENEZ_VERSION } else { '1.0.0' }),
    [string]$Tag     = $(if ($env:KERKENEZ_TAG)     { $env:KERKENEZ_TAG }     else { 'local' }),
    [string]$OutDir  = $(if ($env:KERKENEZ_OUT_DIR) { $env:KERKENEZ_OUT_DIR } else { Join-Path $PSScriptRoot 'dist' }),
    [ValidateSet('ci', 'release')]
    [string]$Mode    = $(if ($env:KERKENEZ_MODE)    { $env:KERKENEZ_MODE }    else { 'ci' })
)
$ErrorActionPreference = 'Stop'
$numVer = if ($Version -match '^(\d+\.\d+\.\d+)') { "$($Matches[1]).0" } else { '1.0.0.0' }
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

dotnet build -c Release -p:Version=$Version -p:FileVersion=$numVer -p:AssemblyVersion=$numVer
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

dotnet test -c Release --no-build
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

dotnet publish "src/MyApp/MyApp.csproj" -c Release -r win-x64 `
    --self-contained false `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:Version=$Version -p:FileVersion=$numVer -p:AssemblyVersion=$numVer `
    -o $OutDir
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
```

### Rust (Windows / Linux)

`kerkenez.project.json`:
```json
{
  "id": "my-rust-tool",
  "name": "My Rust Tool",
  "runner": "windows-latest",
  "build": "build.ps1",
  "toolchains": {
    "rust": "stable"
  }
}
```

`build.ps1`:
```powershell
param([string]$Version, [string]$Tag, [string]$OutDir, [string]$Mode)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
cargo test --release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
cargo build --release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Copy-Item -LiteralPath "target/release/my-rust-tool.exe" -Destination $OutDir -Force
```

### Go (Linux)

`kerkenez.project.json`:
```json
{
  "id": "my-go-tool",
  "name": "My Go Tool",
  "runner": "ubuntu-latest",
  "build": "build.sh",
  "toolchains": {
    "go": "1.24"
  }
}
```

`build.sh`:
```bash
#!/usr/bin/env bash
set -euo pipefail
mkdir -p "$KERKENEZ_OUT_DIR"
go test ./...
go build -ldflags "-s -w -X main.version=$KERKENEZ_VERSION" -o "$KERKENEZ_OUT_DIR/my-go-tool" .
```

### Node.js / TypeScript

`kerkenez.project.json`:
```json
{
  "id": "my-node-tool",
  "name": "My Node Tool",
  "runner": "ubuntu-latest",
  "build": "build.sh",
  "toolchains": {
    "node": "22"
  }
}
```

`build.sh`:
```bash
#!/usr/bin/env bash
set -euo pipefail
mkdir -p "$KERKENEZ_OUT_DIR"
npm ci
npm test
npm run build
tar -czf "$KERKENEZ_OUT_DIR/my-node-tool-$KERKENEZ_VERSION.tar.gz" -C dist .
```

### Python

`kerkenez.project.json`:
```json
{
  "id": "my-python-tool",
  "name": "My Python Tool",
  "runner": "ubuntu-latest",
  "build": "build.sh",
  "toolchains": {
    "python": "3.12"
  }
}
```

`build.sh`:
```bash
#!/usr/bin/env bash
set -euo pipefail
mkdir -p "$KERKENEZ_OUT_DIR"
python -m pip install --upgrade pip build pytest
pytest
python -m build --outdir "$KERKENEZ_OUT_DIR"
```

### C++ / CMake (Custom Toolchain)

`kerkenez.project.json`:
```json
{
  "id": "my-cpp-tool",
  "name": "My C++ Tool",
  "runner": "windows-latest",
  "build": "build.ps1",
  "toolchains": {}
}
```

`build.ps1`:
```powershell
param([string]$Version, [string]$Tag, [string]$OutDir, [string]$Mode)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
cmake -B build -DCMAKE_BUILD_TYPE=Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
cmake --build build --config Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
ctest --test-dir build -C Release --output-on-failure
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Copy-Item -LiteralPath "build/Release/my-cpp-tool.exe" -Destination $OutDir -Force
```
