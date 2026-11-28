<#
.SYNOPSIS
    One-liner terminal installer for Been Miner on any fresh Windows 10/11 laptop.
    Usage:
      irm https://raw.githubusercontent.com/alchemist4real/been-miner/main/install.ps1 | iex
#>
$ErrorActionPreference = "Stop"

$Repo = "alchemist4real/been-miner"
$ReleaseUrl = "https://github.com/$Repo/releases/latest/download/BeenMiner-Setup.exe"
$TempSetup = Join-Path $env:TEMP "BeenMiner-Setup.exe"

Write-Host "=============================================" -ForegroundColor Cyan
Write-Host "         Been Miner - Terminal Installer      " -ForegroundColor Cyan
Write-Host "=============================================" -ForegroundColor Cyan
Write-Host "Downloading standalone installer from GitHub..." -ForegroundColor Gray

try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri $ReleaseUrl -OutFile $TempSetup -UseBasicParsing
} catch {
    Write-Warning "Could not download release binary ($ReleaseUrl): $_"
    Write-Host "Trying fallback: building from source..." -ForegroundColor Yellow
    $WorkDir = Join-Path $env:TEMP "been-miner-src"
    if (Test-Path $WorkDir) { Remove-Item $WorkDir -Recurse -Force }
    Invoke-WebRequest -Uri "https://github.com/$Repo/archive/refs/heads/main.zip" -OutFile "$WorkDir.zip" -UseBasicParsing
    Expand-Archive -Path "$WorkDir.zip" -DestinationPath $WorkDir -Force
    $BuildScript = Get-ChildItem -Path $WorkDir -Filter "Build-BeenMiner.ps1" -Recurse | Select-Object -First 1
    & $BuildScript.FullName
    $BuiltSetup = Join-Path (Split-Path -Parent (Split-Path -Parent $BuildScript.FullName)) "BeenMiner-Setup.exe"
    Copy-Item -Path $BuiltSetup -Destination $TempSetup -Force
}

Write-Host "Launching Been Miner Setup..." -ForegroundColor Green
Start-Process -FilePath $TempSetup
