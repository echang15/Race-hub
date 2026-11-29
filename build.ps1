<#
.SYNOPSIS
  Builds Race Hub and installs it into SimHub.

.DESCRIPTION
  1. Builds the web dashboards (web\dist) with Node.js.
  2. Builds the SimHub plugin (RaceHub.dll) against your installed SimHub.
  3. Copies RaceHub.dll and the dashboards into the SimHub folder.

  Close SimHub before running. If SimHub is in Program Files, Windows will ask for
  administrator permission for the copy step only.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\build.ps1
.EXAMPLE
  .\build.ps1 -SimHubPath "D:\Games\SimHub"
.EXAMPLE
  .\build.ps1 -Uninstall
#>
param(
    [string]$SimHubPath = "",
    [switch]$SkipWeb,
    [switch]$NoInstall,
    [switch]$InstallOnly,
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'
$repo = $PSScriptRoot

function Fail([string]$msg) {
    Write-Host ""
    Write-Host $msg -ForegroundColor Red
    if ($InstallOnly) { Read-Host "Press Enter to close" | Out-Null }
    exit 1
}
function Step([string]$msg) { Write-Host ""; Write-Host "==> $msg" -ForegroundColor Cyan }

# ---------------------------------------------------------------- find SimHub
if (-not $SimHubPath) { $SimHubPath = $env:SIMHUB_INSTALL_PATH }
if (-not $SimHubPath) {
    $candidates = @(
        (Join-Path ${env:ProgramFiles(x86)} 'SimHub'),
        (Join-Path $env:ProgramFiles 'SimHub'),
        'C:\SimHub', 'D:\SimHub', 'D:\Program Files (x86)\SimHub'
    )
    $SimHubPath = $candidates | Where-Object { $_ -and (Test-Path (Join-Path $_ 'SimHubWPF.exe')) } | Select-Object -First 1
}
if (-not $SimHubPath -or -not (Test-Path (Join-Path $SimHubPath 'SimHub.Plugins.dll'))) {
    Fail "Couldn't find SimHub. Tell the script where it is, e.g.:`n  .\build.ps1 -SimHubPath 'D:\Games\SimHub'"
}
$SimHubPath = (Resolve-Path $SimHubPath).Path.TrimEnd('\') + '\'
# Passed to other programs without the trailing backslash: "...\" would escape the closing quote.
$SimHubArg = $SimHubPath.TrimEnd('\')
Write-Host "SimHub folder: $SimHubPath"

$webDest = Join-Path $SimHubPath 'RaceHub\web'
$out = Join-Path $repo 'src\RaceHub.SimHub\bin\Release\net48'

function Test-Writable([string]$folder) {
    try {
        $probe = Join-Path $folder ('racehub-write-test-' + [guid]::NewGuid().ToString('N') + '.tmp')
        Set-Content -Path $probe -Value 'x' -ErrorAction Stop
        Remove-Item $probe -ErrorAction SilentlyContinue
        return $true
    } catch { return $false }
}

function Ensure-SimHubClosed {
    if (Get-Process -Name 'SimHubWPF' -ErrorAction SilentlyContinue) {
        Fail "SimHub is running. Close it first (right-click the SimHub icon by the clock -> Exit), then run this again."
    }
}

function Elevate-For([string]$mode) {
    Write-Host "Windows needs administrator permission to write to $SimHubPath - a permission prompt will appear." -ForegroundColor Yellow
    $argList = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -SimHubPath `"$SimHubArg`" $mode"
    $p = Start-Process powershell -Verb RunAs -ArgumentList $argList -Wait -PassThru
    exit $p.ExitCode
}

# ---------------------------------------------------------------- uninstall
if ($Uninstall) {
    Ensure-SimHubClosed
    if (-not (Test-Writable $SimHubPath)) { Elevate-For '-Uninstall' }
    Step "Removing Race Hub from SimHub"
    Remove-Item (Join-Path $SimHubPath 'RaceHub.dll'), (Join-Path $SimHubPath 'RaceHub.pdb') -ErrorAction SilentlyContinue
    Remove-Item (Join-Path $SimHubPath 'RaceHub') -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host "Removed. Your settings and recordings in SimHub\PluginsData stay (delete PluginsData\RaceHub to remove recordings)." -ForegroundColor Green
    exit 0
}

# ---------------------------------------------------------------- build
if (-not $InstallOnly) {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        Fail ".NET SDK not found. Install it with:`n  winget install Microsoft.DotNet.SDK.8`nthen open a NEW PowerShell window and run this again."
    }
    if (-not $SkipWeb -and -not (Get-Command npm -ErrorAction SilentlyContinue)) {
        Fail "Node.js not found. Install it with:`n  winget install OpenJS.NodeJS.LTS`nthen open a NEW PowerShell window and run this again."
    }

    if (-not $SkipWeb) {
        Step "Building the web dashboards"
        Push-Location (Join-Path $repo 'web')
        try {
            if (Test-Path 'package-lock.json') { npm ci --no-audit --no-fund } else { npm install --no-audit --no-fund }
            if ($LASTEXITCODE -ne 0) { Fail "Installing web packages failed (see above)." }
            npm run build
            if ($LASTEXITCODE -ne 0) { Fail "Building the web dashboards failed (see above)." }
        } finally { Pop-Location }
    }

    Step "Building the SimHub plugin"
    dotnet build (Join-Path $repo 'src\RaceHub.SimHub\RaceHub.SimHub.csproj') -c Release -nologo "-p:SimHubPath=$SimHubArg"
    if ($LASTEXITCODE -ne 0) { Fail "Building the plugin failed (see the errors above)." }
}

if ($NoInstall) {
    Write-Host ""
    Write-Host "Built, not installed: $out" -ForegroundColor Green
    exit 0
}

# ---------------------------------------------------------------- install
if (-not (Test-Path (Join-Path $out 'RaceHub.dll'))) { Fail "RaceHub.dll not found in $out - build first." }
if (-not (Test-Path (Join-Path $repo 'web\dist\index.html'))) { Fail "The web dashboards aren't built (web\dist). Run without -SkipWeb." }
Ensure-SimHubClosed
if (-not (Test-Writable $SimHubPath)) { Elevate-For '-InstallOnly' }

Step "Installing into SimHub"
Copy-Item (Join-Path $out 'RaceHub.dll') $SimHubPath -Force
if (Test-Path (Join-Path $out 'RaceHub.pdb')) { Copy-Item (Join-Path $out 'RaceHub.pdb') $SimHubPath -Force }
# Any helper DLL (only Newtonsoft.Json, and only if this SimHub lacks it). Never overwrite SimHub's own.
Get-ChildItem $out -Filter '*.dll' | Where-Object { $_.Name -ne 'RaceHub.dll' } | ForEach-Object {
    $dest = Join-Path $SimHubPath $_.Name
    if (-not (Test-Path $dest)) { Copy-Item $_.FullName $dest }
}
if (Test-Path $webDest) { Remove-Item $webDest -Recurse -Force }
New-Item -ItemType Directory -Path $webDest -Force | Out-Null
Copy-Item (Join-Path $repo 'web\dist\*') $webDest -Recurse -Force

Write-Host ""
Write-Host "Race Hub is installed." -ForegroundColor Green
Write-Host "Next: start SimHub. The first time, it asks whether to enable the new 'Race Hub' plugin - say yes."
Write-Host "Then open 'Race Hub' in SimHub's left menu for the dashboard links. Full guide: docs\SETUP.md"
if ($InstallOnly) { Read-Host "Press Enter to close" | Out-Null }
