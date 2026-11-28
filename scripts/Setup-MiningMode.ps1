<#
.SYNOPSIS
    Step-by-step Mining Mode setup:
      1. Choose Intensity Mode first (Hard / Auto / Low)
      2. Auto-detect hardware and pick MULTIPLE compatible cryptos
      3. Input wallet address & pool for each selected crypto
#>
param(
    [ValidateSet("Hard", "Auto", "Low")]
    [string]$Mode,

    [string[]]$Coins,
    [hashtable]$Wallets,
    [string]$Worker = $env:COMPUTERNAME,
    [switch]$NonInteractive
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$ConfigsDir = Join-Path $Root "configs"
$LogsDir = Join-Path $Root "logs"
New-Item -ItemType Directory -Force -Path $ConfigsDir, $LogsDir | Out-Null

. (Join-Path $PSScriptRoot "Get-LaptopCapabilities.ps1")
$cap = Get-LaptopCapabilities

$modes = @{
    "Hard" = @{
        ThreadsHint = 100
        CpuMaxPct   = 100
        Priority    = "Normal"
        AutoReduce  = $false
        Desc        = "HARD MODE (Budget laptop / Full throttle: 100% threads, 100% CPU, Normal priority)"
    }
    "Auto" = @{
        ThreadsHint = 85
        CpuMaxPct   = 95
        Priority    = "BelowNormal"
        AutoReduce  = $true
        Desc        = "AUTO-REDUCE (Auto-detects heavy usage -> throttles to 65% CPU & Idle priority)"
    }
    "Low"  = @{
        ThreadsHint = 50
        CpuMaxPct   = 85
        Priority    = "BelowNormal"
        AutoReduce  = $false
        Desc        = "LOW / QUIET (50% threads, 85% CPU cap, stays cool & silent)"
    }
}

if (-not $NonInteractive) {
    Write-Host "==================================================" -ForegroundColor Cyan
    Write-Host "            MINING MODE SETUP WIZARD              " -ForegroundColor Cyan
    Write-Host "==================================================" -ForegroundColor Cyan
    Write-Host "Detected: $($cap.Manufacturer) $($cap.Model) | $($cap.CpuName) ($($cap.Threads)T) | GPU VRAM: $($cap.MaxDedicatedVramGB) GB`n" -ForegroundColor DarkGray

    # STEP 1: Choose Intensity Mode FIRST
    if (-not $Mode) {
        Write-Host "[STEP 1] Choose Mining Intensity Mode:" -ForegroundColor Yellow
        Write-Host "  1) Hard - $($modes['Hard'].Desc)" -ForegroundColor Red
        Write-Host "  2) Auto - $($modes['Auto'].Desc)" -ForegroundColor Cyan
        Write-Host "  3) Low  - $($modes['Low'].Desc)" -ForegroundColor Green
        $mIn = (Read-Host "Select mode (1/2/3, default 2 = Auto)").Trim().ToLower()
        $Mode = switch ($mIn) {
            "1"    { "Hard" }
            "hard" { "Hard" }
            "3"    { "Low" }
            "low"  { "Low" }
            default { "Auto" }
        }
    }

    # STEP 2: Show all compatible cryptos and allow multiple selection
    if (-not $Coins -or $Coins.Count -eq 0) {
        Write-Host "`n[STEP 2] Select Compatible Cryptos (multiple allowed, comma-separated e.g. 1,5 or ALL):" -ForegroundColor Yellow
        $idx = 1
        foreach ($c in $cap.CompatibleCoins) {
            Write-Host "  $idx) $($c.Code.PadRight(12)) - $($c.Name) [$($c.Target)]"
            $idx++
        }
        $cIn = (Read-Host "Enter numbers/codes (e.g. 1,5 or ALL, default 1)").Trim()
        if ([string]::IsNullOrWhiteSpace($cIn)) {
            $Coins = @($cap.CompatibleCoins[0].Code)
        } elseif ($cIn.ToUpper() -eq "ALL") {
            $Coins = $cap.CompatibleCoins | ForEach-Object { $_.Code }
        } else {
            $picked = @()
            foreach ($tok in ($cIn -split ",")) {
                $t = $tok.Trim()
                if ($t -match "^\d+$") {
                    $i = [int]$t - 1
                    if ($i -ge 0 -and $i -lt $cap.CompatibleCoins.Count) {
                        $picked += $cap.CompatibleCoins[$i].Code
                    }
                } else {
                    $match = $cap.CompatibleCoins | Where-Object { $_.Code -eq $t.ToUpper() }
                    if ($match) { $picked += $match.Code }
                }
            }
            $Coins = $picked | Select-Object -Unique
        }
    }
}

if (-not $Mode) { $Mode = "Auto" }
if (-not $Coins -or $Coins.Count -eq 0) {
    Write-Error "No compatible crypto selected."
}

$modeInfo = $modes[$Mode]
$selectedEntries = @()

# STEP 3: Input wallet address & pool for each chosen coin
foreach ($code in $Coins) {
    $cObj = $cap.CompatibleCoins | Where-Object { $_.Code -eq $code.ToUpper() }
    if (-not $cObj) {
        Write-Warning "Skipping '$code' (not compatible with this laptop's hardware)."
        continue
    }

    $wAddr = if ($Wallets -and $Wallets.ContainsKey($cObj.Code)) { $Wallets[$cObj.Code] } else { "" }
    $poolUrl = $cObj.DefaultPool

    if (-not $NonInteractive) {
        Write-Host "`n[STEP 3] Configure $($cObj.Code) ($($cObj.Name)):" -ForegroundColor Yellow
        if (-not $wAddr) {
            $wAddr = (Read-Host "  Enter $($cObj.Code) Wallet Address").Trim()
        }
        $pIn = (Read-Host "  Pool URL (Press Enter for default: $($cObj.DefaultPool))").Trim()
        if ($pIn) { $poolUrl = $pIn }
    }

    if ([string]::IsNullOrWhiteSpace($wAddr)) {
        Write-Error "Wallet address for $($cObj.Code) cannot be empty."
    }

    $selectedEntries += [ordered]@{
        coin       = $cObj.Code
        coinName   = $cObj.Name
        target     = $cObj.Target
        minerName  = $cObj.MinerName
        exeRelPath = $cObj.ExeRelPath
        wallet     = $wAddr
        worker     = $Worker
        pool       = $poolUrl
        tls        = $cObj.Tls
    }
}

if ($selectedEntries.Count -eq 0) {
    Write-Error "No valid coins saved."
}

$setup = [ordered]@{
    mode        = $Mode
    modeDesc    = $modeInfo.Desc
    threadsHint = $modeInfo.ThreadsHint
    cpuMaxPct   = $modeInfo.CpuMaxPct
    priority    = $modeInfo.Priority
    autoReduce  = $modeInfo.AutoReduce
    worker      = $Worker
    coins       = $selectedEntries
    updatedAt   = (Get-Date).ToString("o")
}

$setupPath = Join-Path $ConfigsDir "user-setup.json"
$setup | ConvertTo-Json -Depth 6 | Set-Content -Path $setupPath -Encoding UTF8

$xmrigCoin = $selectedEntries | Where-Object { $_.coin -in @("XMR", "BTC_NICEHASH") } | Select-Object -First 1
if ($xmrigCoin) {
    $xmrigCfg = [ordered]@{
        autosave = $false
        cpu = [ordered]@{
            enabled           = $true
            "huge-pages"      = $true
            "max-threads-hint"= $modeInfo.ThreadsHint
            priority          = if ($Mode -eq "Hard") { 3 } elseif ($Mode -eq "Low") { 0 } else { 1 }
        }
        "donate-level" = 1
        "log-file"     = "../logs/xmrig.log"
        pools = @(
            [ordered]@{
                url  = $xmrigCoin.pool
                user = "$($xmrigCoin.wallet).$Worker"
                pass = "x"
                tls  = $xmrigCoin.tls
            }
        )
    }
    $xmrigCfg | ConvertTo-Json -Depth 5 | Set-Content -Path (Join-Path $ConfigsDir "xmrig-cpu-safe.json") -Encoding UTF8
}

Write-Host "`n[Setup Saved] $setupPath" -ForegroundColor Green
Write-Host "  Mode:  $($modeInfo.Desc)"
Write-Host "  Coins: $(($selectedEntries | ForEach-Object { "$($_.coin) [$($_.target)]" }) -join ', ')"
Write-Host "`nRun .\scripts\Enter-MiningMode.ps1 to start!" -ForegroundColor Cyan
