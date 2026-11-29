<#
.SYNOPSIS
    Erstellt die Windows-Auslieferung von PhosphorForge:
    1. Tests (abschaltbar mit -SkipTests)
    2. dotnet publish: self-contained Single-File, win-x64, ReadyToRun → dist\publish
    3. Inno-Setup-Installer → dist\PhosphorForge-Setup-<Version>.exe
.PARAMETER SkipTests
    Tests überspringen (nur für schnelle Probe-Builds).
.PARAMETER SkipInstaller
    Nur veröffentlichen, keinen Installer bauen (z. B. wenn Inno Setup fehlt).
.EXAMPLE
    .\build\publish.ps1
#>
[CmdletBinding()]
param(
    [switch]$SkipTests,
    [switch]$SkipInstaller
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root 'dist'
$publishDir = Join-Path $dist 'publish'
$appProject = Join-Path $root 'src\PhosphorForge.App\PhosphorForge.App.csproj'
$issFile = Join-Path $root 'installer\PhosphorForge.iss'

function Invoke-Step([string]$Name, [scriptblock]$Action) {
    Write-Host "==> $Name" -ForegroundColor Cyan
    $sw = [Diagnostics.Stopwatch]::StartNew()
    & $Action
    if ($LASTEXITCODE -ne 0) {
        throw "$Name fehlgeschlagen (Exit-Code $LASTEXITCODE)."
    }
    Write-Host ("    fertig in {0:n1} s" -f $sw.Elapsed.TotalSeconds) -ForegroundColor DarkGray
}

function Get-AppVersion {
    # Zentrale Versionsnummer steht in Directory.Build.props.
    [xml]$props = Get-Content (Join-Path $root 'Directory.Build.props') -Raw
    $node = $props.Project.PropertyGroup | Where-Object { $_.PSObject.Properties['Version'] } | Select-Object -First 1
    if (-not $node -or -not $node.Version) {
        throw 'Keine <Version> in Directory.Build.props gefunden.'
    }
    return $node.Version.Trim()
}

function Find-InnoSetup {
    $candidates = @()
    $cmd = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
    if ($cmd) { $candidates += $cmd.Source }
    foreach ($base in @(${env:ProgramFiles(x86)}, $env:ProgramFiles, (Join-Path $env:LOCALAPPDATA 'Programs'))) {
        if ($base) { $candidates += (Join-Path $base 'Inno Setup 6\ISCC.exe') }
    }
    foreach ($key in @('HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1',
                       'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1',
                       'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1')) {
        $location = (Get-ItemProperty -Path $key -ErrorAction SilentlyContinue).InstallLocation
        if ($location) { $candidates += (Join-Path $location 'ISCC.exe') }
    }
    return $candidates | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'dotnet CLI nicht gefunden. Bitte .NET 10 SDK installieren.'
}

$version = Get-AppVersion
Write-Host "PhosphorForge $version" -ForegroundColor Green

Push-Location $root
try {
    if (-not $SkipTests) {
        Invoke-Step 'Build und Tests' { & (Join-Path $PSScriptRoot 'build.ps1') }
    }

    if (Test-Path $publishDir) {
        Remove-Item $publishDir -Recurse -Force
    }

    Invoke-Step 'Veröffentlichen (win-x64, Single-File, ReadyToRun)' {
        dotnet publish $appProject -c Release -r win-x64 --self-contained true --nologo `
            -p:PublishSingleFile=true `
            -p:PublishReadyToRun=true `
            -p:IncludeNativeLibrariesForSelfExtract=true `
            -p:DebugType=none `
            -o $publishDir
    }

    $exe = Join-Path $publishDir 'PhosphorForge.exe'
    if (-not (Test-Path $exe)) { throw "Veröffentlichung unvollständig: $exe fehlt." }
    foreach ($folder in 'presets', 'demos') {
        if (-not (Test-Path (Join-Path $publishDir $folder))) { throw "Ordner '$folder' fehlt in $publishDir." }
    }
    Copy-Item (Join-Path $root 'README.md') $publishDir
    Copy-Item (Join-Path $root 'docs\USER_GUIDE.md') $publishDir

    if ($SkipInstaller) {
        Write-Host "Fertig (ohne Installer): $publishDir" -ForegroundColor Green
        return
    }

    $iscc = Find-InnoSetup
    if (-not $iscc) {
        throw "Inno Setup 6 nicht gefunden. Bitte von https://jrsoftware.org/isdl.php installieren (oder mit -SkipInstaller nur veröffentlichen)."
    }

    Invoke-Step 'Installer bauen (Inno Setup)' {
        & $iscc /Q "/DAppVersion=$version" "/DSourceDir=$publishDir" "/DOutputDir=$dist" $issFile
    }

    $setup = Join-Path $dist "PhosphorForge-Setup-$version.exe"
    if (-not (Test-Path $setup)) { throw "Installer wurde nicht erzeugt: $setup" }
    $size = (Get-Item $setup).Length / 1MB
    Write-Host ("Fertig: {0} ({1:n1} MB)" -f $setup, $size) -ForegroundColor Green
}
finally {
    Pop-Location
}
