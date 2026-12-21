param(
    [string]$Version = $(if ($env:KERKENEZ_VERSION) { $env:KERKENEZ_VERSION } else { '1.0.0' }),
    [string]$Tag     = $(if ($env:KERKENEZ_TAG)     { $env:KERKENEZ_TAG }     else { 'local' }),
    [string]$OutDir  = $(if ($env:KERKENEZ_OUT_DIR) { $env:KERKENEZ_OUT_DIR } else { Join-Path $PSScriptRoot 'dist' }),
    [ValidateSet('ci', 'release')]
    [string]$Mode    = $(if ($env:KERKENEZ_MODE)    { $env:KERKENEZ_MODE }    else { 'ci' }),
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# MSBuild FileVersion and AssemblyVersion require strictly numeric Major.Minor.Patch.Revision.
$assemblyVersion = if ($Version -match '^(\d+\.\d+\.\d+)') { "$($Matches[1]).0" } else { '1.0.0.0' }
$solutionPath = Join-Path -Path $PSScriptRoot -ChildPath 'GenshinOverlayLauncher.slnx'
$appProjectPath = Join-Path -Path $PSScriptRoot -ChildPath 'src\GenshinOverlay.App\GenshinOverlay.App.csproj'
$stagingDir = Join-Path -Path ([System.IO.Path]::GetTempPath()) -ChildPath ("genshin-overlay-publish-" + [System.Guid]::NewGuid().ToString('N'))

New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
New-Item -ItemType Directory -Path $stagingDir -Force | Out-Null

Write-Host "=== Building GenshinOverlay&Launcher (mode=$Mode, tag=$Tag, version=$Version, fileVersion=$assemblyVersion) ==="

try {
    & dotnet build $solutionPath -c Release `
        "-p:Version=$Version" `
        "-p:FileVersion=$assemblyVersion" `
        "-p:AssemblyVersion=$assemblyVersion"
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed with exit code $LASTEXITCODE."
    }

    if (-not $SkipTests) {
        & dotnet test $solutionPath -c Release --no-build
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet test failed with exit code $LASTEXITCODE."
        }
    }

    & dotnet publish $appProjectPath -c Release -r win-x64 `
        --self-contained false `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        "-p:Version=$Version" `
        "-p:FileVersion=$assemblyVersion" `
        "-p:AssemblyVersion=$assemblyVersion" `
        -o $stagingDir
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE."
    }

    $exeSource = Join-Path -Path $stagingDir -ChildPath 'GenshinOverlayLauncher.exe'
    if (-not (Test-Path -LiteralPath $exeSource -PathType Leaf)) {
        throw "Expected published executable not found: $exeSource"
    }

    $exeDest = Join-Path -Path $OutDir -ChildPath 'GenshinOverlayLauncher.exe'
    $zipDest = Join-Path -Path $OutDir -ChildPath 'GenshinOverlayLauncher.zip'

    Copy-Item -LiteralPath $exeSource -Destination $exeDest -Force
    Compress-Archive -LiteralPath $exeSource -DestinationPath $zipDest -Force

    if (-not (Test-Path -LiteralPath $exeDest -PathType Leaf) -or -not (Test-Path -LiteralPath $zipDest -PathType Leaf)) {
        throw "Failed to create expected release artifacts in '$OutDir'."
    }

    Write-Host "Artifacts written to '$OutDir':"
    Get-Item -LiteralPath $exeDest, $zipDest | ForEach-Object {
        Write-Host ("  - {0} ({1:N0} bytes)" -f $_.Name, $_.Length)
    }
} finally {
    if (Test-Path -LiteralPath $stagingDir) {
        Remove-Item -LiteralPath $stagingDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
