<#
.SYNOPSIS
    Restore, Release-Build und Tests für PhosphorForge.
.EXAMPLE
    .\build\build.ps1
    .\build\build.ps1 -Configuration Debug -SkipTests
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $root 'PhosphorForge.sln'

function Invoke-Step([string]$Name, [scriptblock]$Action) {
    Write-Host "==> $Name" -ForegroundColor Cyan
    $sw = [Diagnostics.Stopwatch]::StartNew()
    & $Action
    if ($LASTEXITCODE -ne 0) {
        throw "$Name fehlgeschlagen (Exit-Code $LASTEXITCODE)."
    }
    Write-Host ("    fertig in {0:n1} s" -f $sw.Elapsed.TotalSeconds) -ForegroundColor DarkGray
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'dotnet CLI nicht gefunden. Bitte .NET 10 SDK installieren.'
}

Push-Location $root
try {
    Invoke-Step 'Restore' { dotnet restore $solution --nologo }
    Invoke-Step "Build ($Configuration)" { dotnet build $solution -c $Configuration --no-restore --nologo }
    if (-not $SkipTests) {
        Invoke-Step 'Tests' { dotnet test $solution -c $Configuration --no-build --nologo }
    }
    Write-Host 'Build erfolgreich.' -ForegroundColor Green
}
finally {
    Pop-Location
}
