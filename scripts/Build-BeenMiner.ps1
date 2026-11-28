<#
.SYNOPSIS
    Generates white minimalistic HD branding icon, compiles BeenMiner.exe,
    and packages BeenMiner-Setup.exe (standalone Windows installer).
#>
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$Csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $Csc)) {
    throw "Built-in C# compiler not found at $Csc"
}

# 1. Generate HD icon & logo
& (Join-Path $PSScriptRoot "Generate-BrandingIcon.ps1")

$Ico = Join-Path $Root "assets\been-miner.ico"
$AppSrc = Join-Path $Root "src\BeenMiner.cs"
$AppExe = Join-Path $Root "BeenMiner.exe"
$SetupSrc = Join-Path $Root "src\BeenMinerInstaller.cs"
$SetupExe = Join-Path $Root "BeenMiner-Setup.exe"

# 2. Compile BeenMiner.exe with custom HD icon
& $Csc /nologo /target:winexe /optimize+ /win32icon:"$Ico" /out:"$AppExe" `
    /r:System.dll `
    /r:System.Drawing.dll `
    /r:System.Windows.Forms.dll `
    /r:System.Management.dll `
    /r:System.Web.Extensions.dll `
    /r:System.IO.Compression.FileSystem.dll `
    "$AppSrc"

if ($LASTEXITCODE -ne 0) { throw "BeenMiner.exe compilation failed" }
Write-Host "[BUILD] Compiled BeenMiner.exe" -ForegroundColor Green

# 3. Compile standalone BeenMiner-Setup.exe embedding BeenMiner.exe and been-miner.ico
& $Csc /nologo /target:winexe /optimize+ /win32icon:"$Ico" /out:"$SetupExe" `
    /resource:"$AppExe",BeenMiner.exe `
    /resource:"$Ico",been-miner.ico `
    /r:System.dll `
    /r:System.Drawing.dll `
    /r:System.Windows.Forms.dll `
    /r:System.Web.Extensions.dll `
    "$SetupSrc"

if ($LASTEXITCODE -ne 0) { throw "BeenMiner-Setup.exe compilation failed" }
Write-Host "[BUILD] Compiled standalone installer: $SetupExe" -ForegroundColor Green
